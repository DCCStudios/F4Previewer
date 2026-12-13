using FO4_Base_Library;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;
using PixelFormat=OpenTK.Graphics.OpenGL4.PixelFormat;

namespace FO4Preview;

/// <summary>Screen-space shadowing over the solid scene: ambient occlusion (the shadowing of indirect light in creases
/// and where surfaces meet) and contact shadows (short shadows toward the key light that a shadow map is too coarse
/// to hold). It runs after the opaque meshes and before blended ones, reads the depth buffer, and darkens the frame.
/// <para>This is the previewer's own pass, not a port of a game shader. Both terms multiply the finished colour, so
/// occlusion also dims direct light a little and a contact shadow also dims ambient; a renderer with separate light
/// buffers would apply each to its own light only.</para></summary>
public sealed class ScreenShadows:IDisposable
{
    public bool AmbientOcclusion=true,ContactShadows=true;
    /// <summary>Occlusion reach and contact shadow length in game units (a human is about 120 tall). Both shrink for
    /// surfaces close to the camera, to 13% and 6.5% of the distance.</summary>
    public float OcclusionRadius=14,ContactLength=7;
    /// <summary>How dark full occlusion and a full contact shadow get: 1 = black.</summary>
    public float OcclusionStrength=.85f,ContactStrength=.6f;
    public bool LastDrawn{get;private set;}
    public string? Diagnostic{get;private set;}
    int shadeProgram,blurProgram,composeProgram,emptyVao,depthFbo,sceneDepth,width,height;
    readonly int[] shadeFbo=new int[2],shadeTexture=new int[2];
    bool failed;int failedWidth,failedHeight;

    const string FullscreenVertex="""
        #version 330 core
        out vec2 uv;
        void main(){vec2 p[3]=vec2[](vec2(-1.,-1.),vec2(3.,-1.),vec2(-1.,3.));uv=p[gl_VertexID]*.5+.5;gl_Position=vec4(p[gl_VertexID],0.,1.);}
        """;

    // Red = ambient occlusion (1 = open), green = contact shadow visibility (1 = lit).
    // Occlusion is the Scalable Ambient Obscurance estimator (McGuire et al. 2012): samples on a spiral around the
    // pixel, each weighted by how far above the surface it sits. Contact shadows march a short ray toward the light
    // in view space and test it against the depth buffer.
    const string ShadeFragment="""
        #version 330 core
        in vec2 uv;out vec2 shade;
        uniform sampler2D sceneDepth;uniform mat4 projection;uniform mat4 inverseProjection;
        uniform vec3 lightView;uniform vec2 texel;uniform vec4 settings;   // occlusion radius, contact length, occlusion on, contact on
        const int OcclusionSamples=28;const int ContactSteps=40;const float Turns=7.;
        vec3 viewPosition(vec2 t){float d=textureLod(sceneDepth,t,0.).r;vec4 p=inverseProjection*vec4(t*2.-1.,d*2.-1.,1.);return p.xyz/p.w;}
        float noise(vec2 p){return fract(52.9829189*fract(dot(p,vec2(.06711056,.00583715))));}
        void main(){
            float depth=textureLod(sceneDepth,uv,0.).r;
            if(depth>=1.){shade=vec2(1.);return;}
            vec3 P=viewPosition(uv);
            // Normal from the depth buffer; at a depth edge take the neighbour on the pixel's own surface.
            vec2 low=texel*.5,high=1.-texel*.5;
            vec3 l=viewPosition(clamp(uv-vec2(texel.x,0.),low,high)),r=viewPosition(clamp(uv+vec2(texel.x,0.),low,high)),d=viewPosition(clamp(uv-vec2(0.,texel.y),low,high)),u=viewPosition(clamp(uv+vec2(0.,texel.y),low,high));
            vec3 dx=abs(l.z-P.z)<abs(r.z-P.z)?P-l:r-P;vec3 dy=abs(d.z-P.z)<abs(u.z-P.z)?P-d:u-P;
            vec3 N=normalize(cross(dx,dy));
            float range=-P.z;float spin=noise(gl_FragCoord.xy);
            float occlusion=1.;
            if(settings.z>0.){
                // The reach shrinks with distance to the camera: a first-person weapon sits 10 to 30 units away, where the
                // full radius would span the whole model and darken all of it.
                float radius=min(settings.x,.13*range);
                vec2 reach=min(radius*vec2(projection[0][0],projection[1][1])*.5/max(range,.001),vec2(.2));
                float bias=.012*range+.12,sum=0.;
                for(int i=0;i<OcclusionSamples;i++){
                    float a=(float(i)+.5)/float(OcclusionSamples),angle=a*Turns*6.2831853+spin*6.2831853;
                    vec2 at=uv+a*vec2(cos(angle),sin(angle))*reach;
                    if(at.x<0.||at.x>1.||at.y<0.||at.y>1.)continue;
                    vec3 v=viewPosition(at)-P;float vv=dot(v,v),vn=dot(v,N);
                    float f=max(radius*radius-vv,0.);
                    sum+=f*f*f*max((vn-bias)/(vv+.01),0.);
                }
                float r2=radius*radius;
                occlusion=max(0.,1.-sum*5./(r2*r2*r2)*radius/float(OcclusionSamples)*1.4);
            }
            float lit=1.;
            if(settings.w>0.&&dot(N,lightView)>0.){
                float reach=min(settings.y,.065*range);
                vec3 origin=P+N*(.004*range+.03*reach);float thickness=.35*reach+.012*range;
                for(int i=0;i<ContactSteps;i++){
                    float t=(float(i)+spin)/float(ContactSteps);
                    vec3 s=origin+lightView*(reach*t);
                    vec4 c=projection*vec4(s,1.);if(c.w<=0.)break;vec2 at=c.xy/c.w*.5+.5;
                    if(at.x<0.||at.x>1.||at.y<0.||at.y>1.)break;
                    float behind=viewPosition(at).z-s.z;   // above 0: the scene is in front of the ray point
                    if(behind>.03*reach+.004*range&&behind<thickness){lit=smoothstep(.55,1.,t);break;}
                }
            }
            shade=vec2(occlusion,lit);
        }
        """;

    // Nine taps along one axis, weighted down across depth steps so shadows do not bleed over silhouettes.
    const string BlurFragment="""
        #version 330 core
        in vec2 uv;out vec2 shade;
        uniform sampler2D source;uniform sampler2D sceneDepth;uniform mat4 inverseProjection;uniform vec2 axis;
        float viewDepth(vec2 t){float d=textureLod(sceneDepth,t,0.).r;vec4 p=inverseProjection*vec4(t*2.-1.,d*2.-1.,1.);return -p.z/p.w;}
        void main(){
            float z=viewDepth(uv);vec2 sum=vec2(0.);float total=0.;
            for(int i=-4;i<=4;i++){
                vec2 at=uv+axis*float(i);float w=exp(-float(i*i)/8.)*max(0.,1.-abs(viewDepth(at)-z)/(.02*z+.6));
                sum+=textureLod(source,at,0.).rg*w;total+=w;
            }
            shade=total>0.?sum/total:textureLod(source,uv,0.).rg;
        }
        """;

    const string ComposeFragment="""
        #version 330 core
        in vec2 uv;out vec4 frag;
        uniform sampler2D source;uniform vec2 strength;
        void main(){vec2 s=textureLod(source,uv,0.).rg;frag=vec4(vec3(mix(1.,s.r,strength.x)*mix(1.,s.g,strength.y)),1.);}
        """;

    static int Compile(string vertex,string fragment)
    {
        int Stage(ShaderType type,string source){int s=GL.CreateShader(type);GL.ShaderSource(s,source);GL.CompileShader(s);GL.GetShader(s,ShaderParameter.CompileStatus,out int ok);if(ok==0){string error=GL.GetShaderInfoLog(s);GL.DeleteShader(s);throw new InvalidOperationException("screen shadow shader: "+error);}return s;}
        int vs=Stage(ShaderType.VertexShader,vertex),fs=Stage(ShaderType.FragmentShader,fragment),p=GL.CreateProgram();
        GL.AttachShader(p,vs);GL.AttachShader(p,fs);GL.LinkProgram(p);GL.DeleteShader(vs);GL.DeleteShader(fs);
        GL.GetProgram(p,GetProgramParameterName.LinkStatus,out int linked);if(linked==0)throw new InvalidOperationException("screen shadow shader: "+GL.GetProgramInfoLog(p));return p;
    }

    void Initialize()
    {
        if(shadeProgram!=0)return;
        shadeProgram=Compile(FullscreenVertex,ShadeFragment);blurProgram=Compile(FullscreenVertex,BlurFragment);composeProgram=Compile(FullscreenVertex,ComposeFragment);
        emptyVao=GL.GenVertexArray();depthFbo=GL.GenFramebuffer();sceneDepth=GL.GenTexture();
        for(int i=0;i<2;i++){shadeFbo[i]=GL.GenFramebuffer();shadeTexture[i]=GL.GenTexture();}
    }

    void Resize(int w,int h)
    {
        if(width==w&&height==h)return;width=w;height=h;
        void Clamp(){GL.TexParameter(TextureTarget.Texture2D,TextureParameterName.TextureWrapS,(int)TextureWrapMode.ClampToEdge);GL.TexParameter(TextureTarget.Texture2D,TextureParameterName.TextureWrapT,(int)TextureWrapMode.ClampToEdge);}
        GL.BindTexture(TextureTarget.Texture2D,sceneDepth);
        GL.TexImage2D(TextureTarget.Texture2D,0,PixelInternalFormat.DepthComponent24,w,h,0,PixelFormat.DepthComponent,PixelType.UnsignedInt,IntPtr.Zero);
        GL.TexParameter(TextureTarget.Texture2D,TextureParameterName.TextureMinFilter,(int)TextureMinFilter.Nearest);GL.TexParameter(TextureTarget.Texture2D,TextureParameterName.TextureMagFilter,(int)TextureMagFilter.Nearest);Clamp();
        GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer,depthFbo);
        GL.FramebufferTexture2D(FramebufferTarget.DrawFramebuffer,FramebufferAttachment.DepthAttachment,TextureTarget.Texture2D,sceneDepth,0);GL.DrawBuffer(DrawBufferMode.None);
        if(GL.CheckFramebufferStatus(FramebufferTarget.DrawFramebuffer)!=FramebufferErrorCode.FramebufferComplete)throw new InvalidOperationException("screen shadow depth framebuffer is incomplete");
        for(int i=0;i<2;i++){
            GL.BindTexture(TextureTarget.Texture2D,shadeTexture[i]);
            GL.TexImage2D(TextureTarget.Texture2D,0,PixelInternalFormat.Rg8,w,h,0,PixelFormat.Rg,PixelType.UnsignedByte,IntPtr.Zero);
            GL.TexParameter(TextureTarget.Texture2D,TextureParameterName.TextureMinFilter,(int)TextureMinFilter.Linear);GL.TexParameter(TextureTarget.Texture2D,TextureParameterName.TextureMagFilter,(int)TextureMagFilter.Linear);Clamp();
            GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer,shadeFbo[i]);
            GL.FramebufferTexture2D(FramebufferTarget.DrawFramebuffer,FramebufferAttachment.ColorAttachment0,TextureTarget.Texture2D,shadeTexture[i],0);GL.DrawBuffer(DrawBufferMode.ColorAttachment0);
            if(GL.CheckFramebufferStatus(FramebufferTarget.DrawFramebuffer)!=FramebufferErrorCode.FramebufferComplete)throw new InvalidOperationException("screen shadow framebuffer is incomplete");
        }
    }

    /// <summary>Darkens the frame drawn so far. <paramref name="lightWorld"/> points from the surface toward the key light.</summary>
    public void Draw(Matrix4 projection,OrbitCamera camera,Vector3 lightWorld)
    {
        LastDrawn=false;
        if(!(AmbientOcclusion||ContactShadows))return;
        GL.GetInteger(GetPName.DrawFramebufferBinding,out int target);GL.GetInteger(GetPName.ReadFramebufferBinding,out int oldRead);
        GL.GetInteger(GetPName.CurrentProgram,out int oldProgram);GL.GetInteger(GetPName.VertexArrayBinding,out int oldVao);GL.GetInteger(GetPName.ActiveTexture,out int oldUnit);
        GL.GetInteger(GetPName.BlendSrcRgb,out int srcRgb);GL.GetInteger(GetPName.BlendDstRgb,out int dstRgb);GL.GetInteger(GetPName.BlendSrcAlpha,out int srcAlpha);GL.GetInteger(GetPName.BlendDstAlpha,out int dstAlpha);
        int[] viewport=new int[4];GL.GetInteger(GetPName.Viewport,viewport);GL.GetBoolean(GetPName.DepthWritemask,out bool depthMask);
        // Nothing to shade in an empty viewport (a minimised window). A failure stands until the viewport changes size,
        // so one bad frame does not switch the pass off for the session.
        if(viewport[2]<=0||viewport[3]<=0)return;
        if(failed){if(viewport[2]==failedWidth&&viewport[3]==failedHeight)return;failed=false;Diagnostic=null;width=height=0;}
        GL.GetInteger(GetPName.PolygonMode,out int polygonMode);
        var caps=new[]{EnableCap.Blend,EnableCap.DepthTest,EnableCap.CullFace,EnableCap.FramebufferSrgb,EnableCap.SampleShading};var states=caps.Select(GL.IsEnabled).ToArray();
        GL.ActiveTexture(TextureUnit.Texture1);GL.GetInteger(GetPName.TextureBinding2D,out int bound1);
        GL.ActiveTexture(TextureUnit.Texture0);GL.GetInteger(GetPName.TextureBinding2D,out int bound0);
        try{
            Initialize();Resize(viewport[2],viewport[3]);
            // A wireframe shape can leave line mode set; these are filled triangles.
            GL.PolygonMode(MaterialFace.FrontAndBack,PolygonMode.Fill);
            // The window's depth buffer, resolved to one sample per pixel.
            GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer,target);GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer,depthFbo);
            while(GL.GetError()!=ErrorCode.NoError){}
            GL.BlitFramebuffer(viewport[0],viewport[1],viewport[0]+width,viewport[1]+height,0,0,width,height,ClearBufferMask.DepthBufferBit,BlitFramebufferFilter.Nearest);
            // GL does not throw. A driver that refuses this depth copy would leave the texture empty and the pass would
            // darken the whole frame, so the error is turned into the pass switching itself off with a note.
            if(GL.GetError() is var blitError&&blitError!=ErrorCode.NoError)throw new InvalidOperationException("the driver refused the depth copy ("+blitError+")");
            GL.Disable(EnableCap.DepthTest);GL.DepthMask(false);GL.Disable(EnableCap.CullFace);GL.Disable(EnableCap.FramebufferSrgb);GL.Disable(EnableCap.Blend);GL.Disable(EnableCap.SampleShading);
            GL.Viewport(0,0,width,height);GL.BindVertexArray(emptyVao);
            var inverse=projection.Inverted();var light=Vector3.TransformNormal(lightWorld,camera.GetViewMatrix());if(light.LengthSquared>1e-12f)light.Normalize();
            var texel=new Vector2(1f/width,1f/height);

            GL.UseProgram(shadeProgram);int S(string name)=>GL.GetUniformLocation(shadeProgram,name);
            GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer,shadeFbo[0]);
            GL.ActiveTexture(TextureUnit.Texture0);GL.BindTexture(TextureTarget.Texture2D,sceneDepth);GL.Uniform1(S("sceneDepth"),0);
            GL.UniformMatrix4(S("projection"),false,ref projection);GL.UniformMatrix4(S("inverseProjection"),false,ref inverse);
            GL.Uniform3(S("lightView"),light);GL.Uniform2(S("texel"),texel);
            GL.Uniform4(S("settings"),OcclusionRadius,ContactLength,AmbientOcclusion?1f:0f,ContactShadows&&light.LengthSquared>.5f?1f:0f);
            GL.DrawArrays(PrimitiveType.Triangles,0,3);

            GL.UseProgram(blurProgram);int B(string name)=>GL.GetUniformLocation(blurProgram,name);
            GL.Uniform1(B("source"),0);GL.Uniform1(B("sceneDepth"),1);GL.UniformMatrix4(B("inverseProjection"),false,ref inverse);
            GL.ActiveTexture(TextureUnit.Texture1);GL.BindTexture(TextureTarget.Texture2D,sceneDepth);GL.ActiveTexture(TextureUnit.Texture0);
            for(int pass=0;pass<2;pass++){
                GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer,shadeFbo[1-pass]);GL.BindTexture(TextureTarget.Texture2D,shadeTexture[pass]);
                GL.Uniform2(B("axis"),pass==0?new Vector2(texel.X,0):new Vector2(0,texel.Y));
                GL.DrawArrays(PrimitiveType.Triangles,0,3);
            }

            GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer,target);GL.Viewport(viewport[0],viewport[1],viewport[2],viewport[3]);
            GL.UseProgram(composeProgram);GL.BindTexture(TextureTarget.Texture2D,shadeTexture[0]);
            GL.Uniform1(GL.GetUniformLocation(composeProgram,"source"),0);GL.Uniform2(GL.GetUniformLocation(composeProgram,"strength"),Math.Clamp(OcclusionStrength,0,1),Math.Clamp(ContactStrength,0,1));
            GL.Enable(EnableCap.Blend);GL.BlendFuncSeparate(BlendingFactorSrc.Zero,BlendingFactorDest.SrcColor,BlendingFactorSrc.Zero,BlendingFactorDest.One);
            GL.DrawArrays(PrimitiveType.Triangles,0,3);
            LastDrawn=true;
        }catch(Exception ex){failed=true;failedWidth=viewport[2];failedHeight=viewport[3];Diagnostic="Screen shadows are off: "+ex.Message;}
        finally{
            GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer,oldRead);GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer,target);GL.Viewport(viewport[0],viewport[1],viewport[2],viewport[3]);
            GL.DepthMask(depthMask);GL.BlendFuncSeparate((BlendingFactorSrc)srcRgb,(BlendingFactorDest)dstRgb,(BlendingFactorSrc)srcAlpha,(BlendingFactorDest)dstAlpha);
            for(int i=0;i<caps.Length;i++){if(states[i])GL.Enable(caps[i]);else GL.Disable(caps[i]);}
            GL.ActiveTexture(TextureUnit.Texture1);GL.BindTexture(TextureTarget.Texture2D,bound1);GL.ActiveTexture(TextureUnit.Texture0);GL.BindTexture(TextureTarget.Texture2D,bound0);
            GL.ActiveTexture((TextureUnit)oldUnit);GL.UseProgram(oldProgram);GL.BindVertexArray(oldVao);GL.PolygonMode(MaterialFace.FrontAndBack,(PolygonMode)polygonMode);
        }
    }

    public void Dispose()
    {
        if(shadeProgram!=0){GL.DeleteProgram(shadeProgram);GL.DeleteProgram(blurProgram);GL.DeleteProgram(composeProgram);GL.DeleteVertexArray(emptyVao);GL.DeleteFramebuffer(depthFbo);GL.DeleteTexture(sceneDepth);
            for(int i=0;i<2;i++){GL.DeleteFramebuffer(shadeFbo[i]);GL.DeleteTexture(shadeTexture[i]);}shadeProgram=0;}
    }
}
