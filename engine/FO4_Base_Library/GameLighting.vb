Imports OpenTK.Graphics.OpenGL4
Imports OpenTK.Mathematics

''' <summary>The game's own lighting for the Fallout 4 mesh shader, as the host resolved it from a weather, an hour
''' and the weather's imagespace. While <see cref="Enabled"/> is set the renderer stops using the preview light rig:
''' one directional light (the sun or moon), the weather's directional ambient, and the game's tone curve with the
''' imagespace values replace the four studio lights, the sky and ground ambient and the fixed preview curve.
''' <para>The host fills the fields and calls <see cref="Changed"/>; nothing here reads plugin data. The user's saved
''' rig is never written, so turning this off restores it as it was.</para>
''' <para>Shader sources, from the game's compiled shaders (Shaders011.fxp): ambient = pow(M x (N, 1), 2.2) with M
''' the three rows cb2[6..8] of the deferred sun shader (blob 3114); tone curve = blob 3693; colour table = blob 3643.</para></summary>
Public NotInheritable Class GameLighting
    Private Sub New()
    End Sub

    Public Shared Enabled As Boolean

    ''' <summary>Sun (or moon) direction as the rig's angles: azimuth 0 = world +Y growing toward +X, elevation above
    ''' the horizon. Kept as angles so the shadow pass, which works from rig lights, sees the same direction.</summary>
    Public Shared SunAzimuthDeg As Single
    Public Shared SunElevationDeg As Single = 45.0F
    ''' <summary>Linear light colour as the deferred sun shader receives it (cb2[2]); may exceed 1.</summary>
    Public Shared SunColor As Vector3 = Vector3.One

    ''' <summary>Directional ambient, one row per colour channel, for a WORLD space normal: channel = dot(row, (N, 1)).
    ''' The result is in gamma space; the shader raises it to 2.2 as the game's does.</summary>
    Public Shared AmbientR As Vector4 = New Vector4(0, 0, 0, 0.2F)
    Public Shared AmbientG As Vector4 = New Vector4(0, 0, 0, 0.2F)
    Public Shared AmbientB As Vector4 = New Vector4(0, 0, 0, 0.2F)

    ''' <summary>Scene exposure, the game's clamp(middle gray / (average luminance + 0.001), min, max).</summary>
    Public Shared Exposure As Single = 1.0F
    ''' <summary>The Hable curve's E term (imagespace HDR "tonemap E").</summary>
    Public Shared TonemapE As Single = 0.02F
    Public Shared Saturation As Single = 1.0F
    Public Shared Contrast As Single = 1.0F
    Public Shared Brightness As Single = 1.0F
    ''' <summary>Tint colour in xyz and amount in w.</summary>
    Public Shared Tint As Vector4 = New Vector4(1, 1, 1, 0)
    ''' <summary>The adapted average luminance the game's contrast step pivots on. Only matters when contrast is not 1.</summary>
    Public Shared AverageLuminance As Single = 0.18F
    ''' <summary>Scale of the game's character rim light: 3 x rim strength x (average luminance x 96 + 1.5). 0 = off.</summary>
    Public Shared CharacterLight As Single

    ' The colour table: 16 slices of 16 x 16 side by side (256 x 16), RGBA bytes, already blended by the host.
    Private Shared _lutPixels As Byte()
    Private Shared _lutDirty As Boolean
    Private Shared _lutTexture As Integer
    Public Const LutUnit As Integer = 20

    ''' <summary>Sets the colour table (256 x 16 RGBA, row 0 first) or clears it with Nothing.</summary>
    Public Shared Sub SetLut(rgba As Byte())
        If rgba IsNot Nothing AndAlso rgba.Length <> 256 * 16 * 4 Then Throw New ArgumentException("The colour table must be 256 x 16 RGBA.")
        _lutPixels = rgba
        _lutDirty = True
    End Sub

    Public Shared ReadOnly Property HasLut As Boolean
        Get
            Return _lutPixels IsNot Nothing
        End Get
    End Property

    ''' <summary>The rig the renderer should light and shadow with: the user's while game lighting is off, else one
    ''' shadow casting key light at the sun's angles with the other three lights off. Softness and the ground shadow
    ''' switch stay the user's; darkness is 1, as in the game. Colours here only decide which lights cast; the exact
    ''' light colour and ambient are applied by <see cref="Apply"/>.</summary>
    Public Shared Function EffectiveRig(rig As PreviewLightRig) As PreviewLightRig
        If Not Enabled Then Return rig
        Dim off As New PreviewLight(0, 0, 0, New RigColor(0, 0, 0), False)
        rig.KeyLight = New PreviewLight(1.0F, SunAzimuthDeg, SunElevationDeg, RigColor.White, True)
        rig.FillLeft = off
        rig.FillRight = off
        rig.BackLight = off
        rig.ShadowDarkness = 1.0F
        Return rig
    End Function

    ''' <summary>The linear ambient the shader computes for a world space direction.</summary>
    Public Shared Function Ambient(n As Vector3) As Vector3
        Dim v As New Vector4(n.X, n.Y, n.Z, 1.0F)
        Dim g = Function(row As Vector4) CSng(Math.Pow(Math.Max(Vector4.Dot(row, v), 0.0F), 2.2))
        Return New Vector3(g(AmbientR), g(AmbientG), g(AmbientB))
    End Function

    ''' <summary>Uploads the game lighting uniforms of the Fallout 4 fragment shader. Needs the GL context.</summary>
    Public Shared Sub Upload(shader As Shader_Base_Class)
        shader.SetBool("bGameLighting", Enabled)
        If Not Enabled Then
            shader.SetBool("bGameLut", False)
            Exit Sub
        End If
        shader.SetVector4("gameAmbientR", AmbientR)
        shader.SetVector4("gameAmbientG", AmbientG)
        shader.SetVector4("gameAmbientB", AmbientB)
        shader.SetVector4("gameTone", New Vector4(Exposure, TonemapE, Saturation, AverageLuminance))
        shader.SetVector4("gameGrade", New Vector4(Contrast, Brightness, CharacterLight, 0))
        shader.SetVector4("gameTint", Tint)
        If _lutDirty Then
            _lutDirty = False
            If _lutPixels Is Nothing Then
                If _lutTexture <> 0 Then GL.DeleteTexture(_lutTexture)
                _lutTexture = 0
            Else
                If _lutTexture = 0 Then _lutTexture = GL.GenTexture()
                GL.ActiveTexture(TextureUnit.Texture0 + LutUnit)
                GL.BindTexture(TextureTarget.Texture2D, _lutTexture)
                GL.PixelStore(PixelStoreParameter.UnpackAlignment, 1)
                GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba8, 256, 16, 0, PixelFormat.Rgba, PixelType.UnsignedByte, _lutPixels)
                ' Nearest: the shader blends the eight neighbours itself, so a slice never bleeds into the next one.
                GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, CInt(TextureMinFilter.Nearest))
                GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, CInt(TextureMagFilter.Nearest))
                GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, CInt(TextureWrapMode.ClampToEdge))
                GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, CInt(TextureWrapMode.ClampToEdge))
                GL.ActiveTexture(TextureUnit.Texture0)
            End If
        End If
        shader.SetBool("bGameLut", _lutTexture <> 0)
        If _lutTexture <> 0 Then
            GL.ActiveTexture(TextureUnit.Texture0 + LutUnit)
            GL.BindTexture(TextureTarget.Texture2D, _lutTexture)
            GL.ActiveTexture(TextureUnit.Texture0)
            shader.SetInt("texGameLut", LutUnit)
        End If
    End Sub
End Class
