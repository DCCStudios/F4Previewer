using FO4_Base_Library;
namespace FO4Preview;

public sealed class Viewport : PreviewControl
{
    // Anti-aliasing: 8 samples per pixel on the window's own framebuffer, and every sample of a solid mesh shaded on its own.
    // Plain multisampling only smooths triangle edges; shading per sample also smooths cut-out edges (hair, fences,
    // anything drawn with an alpha test) and specular sparkle, at the cost of running the material shader 8 times
    // per pixel. A driver that cannot give 8 samples gives the most it has.
    public const int AntiAliasSamples=8;
    public Viewport():base(new OpenTK.GLControl.GLControlSettings{API=OpenTK.Windowing.Common.ContextAPI.OpenGL,APIVersion=new Version(4,3),Flags=OpenTK.Windowing.Common.ContextFlags.ForwardCompatible,Profile=OpenTK.Windowing.Common.ContextProfile.Core,NumberOfSamples=AntiAliasSamples}){}
    /// <summary>Samples per pixel the driver granted; 0 or 1 means no anti-aliasing.</summary>
    public int GrantedSamples {get;private set;}
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if(DesignMode||Context==null)return;
        OpenTK.Graphics.OpenGL4.GL.GetInteger(OpenTK.Graphics.OpenGL4.GetPName.Samples,out int samples);GrantedSamples=samples;
        if(samples>1){OpenTK.Graphics.OpenGL4.GL.Enable(OpenTK.Graphics.OpenGL4.EnableCap.Multisample);OpenTK.Graphics.OpenGL4.GL.MinSampleShading(1f);}
    }
    /// <summary>Per-sample shading for the passes that follow. The scene turns it on for the solid and cut-out meshes,
    /// where it smooths alpha-tested edges and highlights, and off again for blended meshes, particles and full
    /// screen passes, which have no hard edges and would only cost 8 times as much.</summary>
    public void ShadePerSample(bool on)
    {
        if(GrantedSamples<=1)return;
        if(on){OpenTK.Graphics.OpenGL4.GL.Enable(OpenTK.Graphics.OpenGL4.EnableCap.Multisample);OpenTK.Graphics.OpenGL4.GL.MinSampleShading(1f);OpenTK.Graphics.OpenGL4.GL.Enable(OpenTK.Graphics.OpenGL4.EnableCap.SampleShading);}
        else OpenTK.Graphics.OpenGL4.GL.Disable(OpenTK.Graphics.OpenGL4.EnableCap.SampleShading);
    }
    public Action? FrameRequested;
    public Action? ManualCameraRequested;
    public bool RequireAlt {get;set;}=true;
    internal bool CanStartDrag(Keys modifiers)=>!RequireAlt||(modifiers&Keys.Alt)!=0;
    // Closest the camera gets to its focus point, in game units. The engine's own limit is 20, which stops well short
    // of a face or a hand.
    public const float ClosestZoom=2;
    Point last;
    MouseButtons drag;
    public void Zoom(float delta){camera.MinDistance=Math.Min(ClosestZoom,camera.MaxDistance);camera.Zoom(delta);}
    protected override void OnMouseDown(MouseEventArgs e)
    {
        Focus();last=e.Location;
        if(CanStartDrag(ModifierKeys)) {ManualCameraRequested?.Invoke();drag=e.Button;Capture=true;}
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        if(drag==MouseButtons.None)return;
        int dx=e.X-last.X,dy=e.Y-last.Y;last=e.Location;
        if(drag==MouseButtons.Left)camera.Rotate(-dx,dy);
        if(drag==MouseButtons.Middle)camera.Pan(dx,dy);
        if(drag==MouseButtons.Right)Zoom((dx-dy)*.08f);
        UpdateRequired=true;Invalidate();
    }
    protected override void OnMouseUp(MouseEventArgs e) {drag=MouseButtons.None;Capture=false;}
    protected override void OnMouseWheel(MouseEventArgs e) {ManualCameraRequested?.Invoke();Zoom(e.Delta/120f);UpdateRequired=true;Invalidate();}
    protected override void OnKeyDown(KeyEventArgs e) {if(e.KeyCode==Keys.F){if(FrameRequested!=null)FrameRequested();else ResetCamera(true);e.Handled=true;}else base.OnKeyDown(e);}
}
