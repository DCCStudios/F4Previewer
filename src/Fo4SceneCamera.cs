using OpenTK.Mathematics;
using M4=OpenTK.Mathematics.Matrix4;

namespace FO4Preview;

// First-person camera: the view the player has. The camera sits on the first-person skeleton's Camera node and takes
// that node's animated transform every frame, so the camera motion a reload clip carries shows. It works on top of
// the orbit camera through the engine's view override, which leaves the orbit state (focus, distance, angles) alone;
// turning the option off shows the orbit view again with its own field of view.
// What Fallout4.exe 1.10.163 does in first person (FirstPersonState::Update 0x1243220, RVAs):
//   - the camera takes the full world transform of the NiCamera under the Camera bone, with no multiplier, clamp or ini
//     gate (bApplyCameraNodeAnimations has no reader on this path);
//   - it writes fDefault1stPersonFOV into the world FOV every frame (0x1243380 to 0x1243393), so floor and sky use the
//     first-person FOV too; fDefaultWorldFOV (70) reaches that field only from the third-person state;
//   - the Camera Control bone's local translation Z is added, in degrees, to both FOVs (fovAnimatorAdjust, 0x124390D);
//   - camera shake (see Fo4SceneCameraShake.cs) is multiplied onto the camera rotation.
public sealed partial class Scene
{
    /// <summary>Skeleton node the first-person camera rides. Present in both the third-person and the _1stPerson
    /// skeleton of the human actor.</summary>
    public const string FirstPersonCameraNode="Camera";
    /// <summary>Sibling of Camera under Root. Its local translation Z is an FOV change in degrees; X and Y drive an image
    /// space effect the previewer does not draw.</summary>
    public const string FirstPersonFovNode="Camera Control";
    /// <summary>Reference aspect ratio of the game's FOV settings (see <see cref="VerticalFov"/>).</summary>
    public const float FovReferenceAspect=16f/9f;
    bool firstPersonCamera;float viewmodelFov=80,worldFov=80;bool firstPersonCameraActive;
    float usedViewmodelFov=80,usedWorldFov=80,fovAdjust;M4 worldShake=M4.Identity;
    // The orbit camera's own field of view, saved when the first override (first person or animated camera) changes it
    // and put back only when neither is active, so the orbit view never keeps an override's FOV.
    float? orbitFov;
    /// <summary>Views the scene from the skeleton's Camera node. Independent of <see cref="FirstPerson"/> (which picks the
    /// first-person meshes), though the two are meant to be used together.</summary>
    public bool FirstPersonCamera{get=>firstPersonCamera;set{firstPersonCamera=value;view.UpdateRequired=true;view.Invalidate();}}
    /// <summary>Field of view for the first-person model in degrees, the game's fDefault1stPersonFOV (default 80).
    /// Clamped to 30..140. Takes effect on the next frame.</summary>
    public float ViewmodelFov{get=>viewmodelFov;set{viewmodelFov=Math.Clamp(value,30,140);view.UpdateRequired=true;view.Invalidate();}}
    /// <summary>Field of view for the floor and sky while the first-person camera is on. Default 80: in first person the
    /// game draws the world with fDefault1stPersonFOV as well; fDefaultWorldFOV (70) is the third-person value. Kept
    /// apart from <see cref="ViewmodelFov"/> because the console can set the two apart. Clamped to 30..140.</summary>
    public float WorldFov{get=>worldFov;set{worldFov=Math.Clamp(value,30,140);view.UpdateRequired=true;view.Invalidate();}}
    /// <summary>The FOVs the last frame used: viewmodel and world after the Camera Control adjust, and the adjust itself.</summary>
    public (float Viewmodel,float World,float Adjust) FirstPersonFovUsed=>(usedViewmodelFov,usedWorldFov,fovAdjust);
    /// <summary>Where the first-person camera was on the last frame it was applied: eye, view direction and up, in world
    /// units. This is the world camera, with any camera shake in it.</summary>
    public (System.Numerics.Vector3 Eye,System.Numerics.Vector3 Forward,System.Numerics.Vector3 Up)? FirstPersonCameraPose{get;private set;}
    /// <summary>One line on what the first-person camera did last frame.</summary>
    public string FirstPersonCameraStatus{get;private set;}="";

    /// <summary>Vertical field of view in degrees for a game FOV setting. The setting is the horizontal angle at a 16:9
    /// picture, and the vertical angle is fixed by the number alone: top = tan(fov/2) * 9/16, right = top * width/height.
    /// So 80 is 50.53 degrees vertical, 80 across at 16:9 and 64.37 across at 4:3. Read from the game executable
    /// (1.10.163, the frustum builders at RVA 0x28201F0 and 0x2820430: constant 0.5625 at 0x2CA2840, no 4:3 constant).
    /// The first-person model is drawn by a second camera with fDefault1stPersonFOV through the same formula.</summary>
    public static float VerticalFov(float gameFov)=>(float)(2*Math.Atan(Math.Tan(gameFov*Math.PI/360)/FovReferenceAspect)*180/Math.PI);
    /// <summary>The horizontal angle that game FOV setting gives at an aspect ratio.</summary>
    public static float HorizontalFov(float gameFov,float aspect)=>(float)(2*Math.Atan(Math.Tan(VerticalFov(gameFov)*Math.PI/360)*aspect)*180/Math.PI);

    void SaveOrbitFov(){if(!firstPersonCameraActive&&!animatedCameraFov)orbitFov??=view.FieldOfViewYDegrees;}
    void RestoreOrbitFov()
    {
        if(firstPersonCameraActive||animatedCameraFov)return;
        if(orbitFov is float fov){view.FieldOfViewYDegrees=fov;orbitFov=null;view.UpdateProjection(true);}
    }
    /// <summary>The shake turns the camera the arms and weapon are drawn with, so the whole picture shakes, as the game's
    /// first-person pass does. False shakes only the floor and sky.</summary>
    public bool CameraShakeMovesViewmodel{get;set;}=true;
    void RestoreFirstPersonFov(){firstPersonCameraActive=false;worldShake=M4.Identity;RestoreOrbitFov();}
    // Hook for the sighted offset. While aiming, the game moves the eye by the weapon's zoom data camera offset rotated by
    // the Camera node's world rotation and scaled by the sighted blend (FirstPersonState::GetTranslation 0x1243BA0, helper
    // 0x1244460). Not specified for the previewer yet, so it adds nothing.
    static Vector3 SightedEyeOffset(M4 cameraWorld)=>Vector3.Zero;
    // Called at the end of BeforeFrame, after the pose, the follow framing and the animated camera.
    void ApplyFirstPersonCamera(M4 actor)
    {
        Vector3 actorAt=new(actor.M41,actor.M42,actor.M43);
        Skeleton.SkeletonDictionary.TryGetValue(FirstPersonCameraNode,out var bone);
        var world=bone!=null?bone.GetGlobalTransform.ToMatrix4()*actor:M4.Identity;
        // Rows of the node's world matrix are its axes. The Camera node is a camera object in the 3ds Max / OpenGL
        // convention: it looks along its own -Z with +Y up and +X right. Its rest rotation in the skeleton NIF maps
        // local Y to world +Z and local Z to world -Y, so at rest that is the actor's forward (+Y) with world up; the
        // NiCamera the first-person skeleton hangs under it carries the inverse rotation, and its axes (X right,
        // Y forward, Z up) are these same three vectors.
        Vector3 eye=new(world.M41,world.M42,world.M43),right=new(world.M11,world.M12,world.M13),forward=-new Vector3(world.M31,world.M32,world.M33),up=new(world.M21,world.M22,world.M23);
        // Distance from the camera to the actor for the shake strength: about eye height for the actor's own clip.
        var shake=UpdateCameraEvents(bone!=null?(eye-actorAt).Length:120.48f);
        if(!firstPersonCamera){if(firstPersonCameraActive)RestoreFirstPersonFov();FirstPersonCameraStatus="";return;}
        if(bone==null){RestoreFirstPersonFov();view.camera.ClearViewOverride();FirstPersonCameraStatus=$"first-person camera: the skeleton has no {FirstPersonCameraNode} node; the orbit camera is used";return;}
        eye+=SightedEyeOffset(world);
        // Camera shake: camera x shake in the game's column-vector form is shake x camera here, with the shake in the
        // camera's own axes X right, Y forward, Z up (the NiCamera's axes). Rows of the product are the shaken axes.
        // Which Euler angle is pitch, roll or yaw follows from those axes (X pitch, Y roll, Z yaw); that the game's
        // conversion uses the same axis order is inferred, not read from the executable.
        Vector3 shakenForward=shake.M21*right+shake.M22*forward+shake.M23*up,shakenUp=shake.M31*right+shake.M32*forward+shake.M33*up;
        // Which pictures the shake moves. In game the shake is multiplied into the camera root's rotation
        // (FirstPersonState::Update, RVA 0x1243220), and the first-person pass copies the main camera's world rotation
        // for its own camera (RVA 0x284FDEF) while the arms are posed from the unshaken Camera node. The arms cannot hang
        // under the camera root, since the camera's rotation is derived from a node of those same arms. So the
        // viewmodel is seen through the shaken camera and the weapon moves on screen with the floor (inferred from those
        // verified facts; the notes list the pass's relation to the camera root as not fully read). Setting
        // CameraShakeMovesViewmodel to false keeps the weapon still and shakes only the floor and sky.
        if(CameraShakeMovesViewmodel){view.camera.SetViewOverride(eye,shakenForward,shakenUp);worldShake=M4.Identity;}
        else{view.camera.SetViewOverride(eye,forward,up);worldShake=shake.IsIdentity?M4.Identity:ViewRotation(M4.LookAt(eye,eye+forward,up).Inverted()*M4.LookAt(eye,eye+shakenForward,shakenUp));}
        FirstPersonCameraPose=(new(eye.X,eye.Y,eye.Z),new(shakenForward.X,shakenForward.Y,shakenForward.Z),new(shakenUp.X,shakenUp.Y,shakenUp.Z));
        FirstPersonCameraUnshakenForward=new(forward.X,forward.Y,forward.Z);
        // Camera Control: local translation Z is added to both FOVs, in degrees of the game setting.
        // Vanilla clips that leave it at rest carry denormals (-2.3e-41); under a ten-thousandth of a degree counts as none.
        fovAdjust=Skeleton.SkeletonDictionary.TryGetValue(FirstPersonFovNode,out var fovBone)&&float.IsFinite(fovBone.LocaLTransform.Translation.Z)&&Math.Abs(fovBone.LocaLTransform.Translation.Z)>=1e-4f?fovBone.LocaLTransform.Translation.Z:0;
        usedViewmodelFov=Math.Clamp(viewmodelFov+fovAdjust,1,170);usedWorldFov=Math.Clamp(worldFov+fovAdjust,1,170);
        SaveOrbitFov();
        float vertical=VerticalFov(usedViewmodelFov);
        if(Math.Abs(view.FieldOfViewYDegrees-vertical)>1e-4f||!firstPersonCameraActive){view.FieldOfViewYDegrees=vertical;view.UpdateProjection(true);}
        firstPersonCameraActive=true;
        float aspect=view.Width/(float)Math.Max(1,view.Height);
        FirstPersonCameraStatus=FormattableString.Invariant($"first-person camera on {FirstPersonCameraNode}: eye ({eye.X:0.##}, {eye.Y:0.##}, {eye.Z:0.##}), forward ({shakenForward.X:0.###}, {shakenForward.Y:0.###}, {shakenForward.Z:0.###}), up ({shakenUp.X:0.###}, {shakenUp.Y:0.###}, {shakenUp.Z:0.###}); viewmodel FOV {usedViewmodelFov:0.#} = {vertical:0.##} vertical, {HorizontalFov(usedViewmodelFov,aspect):0.##} horizontal at aspect {aspect:0.###}; world FOV {usedWorldFov:0.#} = {VerticalFov(usedWorldFov):0.##} vertical for the floor and sky")
            +(fovAdjust!=0?FormattableString.Invariant($"; {FirstPersonFovNode} adds {fovAdjust:0.###} degrees"):"")+(CameraShakeStatus.Length>0?"; "+CameraShakeStatus:"")+(AnimatedCameraSpanActive?"; "+AnimatedCameraSpanStatus:"");
    }
    // The rotation part of a view-space change (the two views share the eye, so the translation cancels up to rounding).
    static M4 ViewRotation(M4 m){m.M41=0;m.M42=0;m.M43=0;m.M14=0;m.M24=0;m.M34=0;m.M44=1;return m;}
    // The floor and the sky are world items: under the first-person camera they are drawn with the world FOV, by
    // rescaling the projection's two focal terms, and with the camera shake, as a view-space rotation in front of the
    // projection (view x shake x projection is the shaken view's picture). The eye is the same, so they still sort
    // against the viewmodel by depth.
    M4 WorldProjection(M4 projection)
    {
        if(!firstPersonCameraActive)return projection;
        float k=(float)(Math.Tan(VerticalFov(usedViewmodelFov)*Math.PI/360)/Math.Tan(VerticalFov(usedWorldFov)*Math.PI/360));
        projection.M11*=k;projection.M22*=k;return worldShake*projection;
    }
}
