''' <summary>
''' Implementación de <see cref="IMountResolver"/> que matchea via convención observada
''' en NIFs vanilla FO4: sockets parent con prefix "P-" matchean children con prefix "C-"
''' cuando comparten el suffix tras el prefix de 2 chars (ambos case-insensitive).
'''
''' A VERIFICAR — la regla está INFERIDA, no confirmada contra spec del engine:
'''   Evidencia actual: ~10 pares observados en HandyRace (P-ArmsTypeA1|0/C-ArmsTypeA1|0,
'''   P-BotCore/C-BotCore, P-BotLegs/C-BotLegs, P-ModSlotA/C-ModSlotA, etc.). Todos
'''   siguen el patrón "P-X" ↔ "C-X".
'''
'''   Pendiente verificar:
'''     - Power Armor frame.nif (Helmet/LArm/RArm/etc): ¿también P-/C-?
'''     - Weapon mods (silenciador, mira): ¿P-Muzzle/C-Muzzle o convención distinta?
'''     - Workshop items / furniture interaction nodes.
'''     - Sockets sin prefix conocido (vanilla no parece usar; defensivo cubierto via
'''       fallback "name tal cual" pero ad hoc).
'''     - Que la regla real del engine sea "match por suffix tras strip" y no "match
'''       exacto Name = PointName" (en vanilla ambas dan el mismo resultado, pero la
'''       implementación correcta importa para mods con naming no-canónico).
'''
'''   Fuente canónica NO encontrada en herramientas de edición de plugins, F4SE source ni nif.xml
'''   docs. Si aparece
'''   evidencia que contradiga el patrón, esta clase debe revisarse ANTES de hardcodear
'''   más excepciones (ver 00-reglas-scope-y-libreria.md).
'''
''' READ FROM Fallout4.exe 1.10.163 on 2026-11-14 (RVAs in brackets). This class does NOT follow these rules yet; the
''' weapon assembler of the FO4 Animation Previewer does (src\Fo4Weapon.cs, whose header has the full list). What
''' was marked above as inferred is settled as follows:
'''   - Names [0x1D67B50]: the socket name and the plug name both lose their first two characters, whatever they
'''     are. There is no test for "P-" or "C-". The rest splits at the first ',' or '|' into a tail and a variant.
'''     Tails are compared byte for byte. Variants are compared ignoring case and only when both sides have one;
'''     the plug's variant is replaced by the mod's attach index, written "%u", when that index is not zero.
'''     Names are pooled strings that ignore case [0x1B43DB0], so two whole names that differ only in case are one
'''     string. A plug and a socket differ in their first two characters and are two strings: whether "C-Dustcover"
'''     fits "P-DustCover" depends on which spelling the running game met first.
'''   - Sockets are looked up on the node the search stands on [0x1D68AE0], not only on a model's root, and the
'''     search walks the whole assembled object depth first from its root, child nodes in array order [0x1D691E0].
'''     The plug names are tried in order against that node's sockets in array order. The first hit wins, so on
'''     duplicate tails the FIRST socket wins, not the last as in ResolveMounts below.
'''   - When the search from the object root fails it is repeated inside every other loaded mod model, attached
'''     or not, indices n-2 down to 0, then 0 up to n-1 [0x2F4CA0]. A plug that finds no socket is not attached.
'''   - A model whose root has no BSConnectPoint::Children at all is attached to the search parent with its own
'''     root transform kept, and ends under the root of the last other loaded mod model [0x1D67DF9].
'''   - Mounting [0x1D67180]: the part root is renamed to the socket's name and its local transform is overwritten
'''     with the socket's rotation (quaternion, w first), translation and scale. It is not composed with the
'''     file's root transform. With the Skinned byte set the root gets identity and every direct child of the
'''     root gets the socket transform [0x1D69EE0].
'''   - The socket's parent node [0x1D670B0]: an empty name means the node that carries the socket. Otherwise the
'''     name is looked up in that node's subtree, then in the nearest fade node at or above it; no hit, or a hit
'''     that is not a node, gives the carrying node. With a variant, a name "X|0" is looked up as "X|" + variant.
'''   - Nodes are moved onto sockets by instance keywords named remapNode_<node>_<socket> (KYWD type 8). Only the
'''     node's translation is set [0x1B1D03].
'''
''' OMOD.AttachPoint KYWD (e.g. "ap_Bot_BotCore") NO interviene en el match — es metadata
''' del CK para validar compatibilidad chunk↔slot al armar la combination, pero el runtime
''' engine usa exclusivamente los strings dentro del NIF.
''' </summary>
Public Class ConnectPointMountResolver
    Implements IMountResolver

    ''' <summary>Singleton stateless. Cualquier consumer puede usar
    ''' <c>ConnectPointMountResolver.Instance</c> sin instanciar.</summary>
    Public Shared ReadOnly Property Instance As New ConnectPointMountResolver()

    Public Function ResolveMounts(host As Nifcontent_Class_Manolo,
                                   addons As IEnumerable(Of MountAddon)) As Dictionary(Of String, MountResolution) Implements IMountResolver.ResolveMounts
        Dim result As New Dictionary(Of String, MountResolution)(StringComparer.OrdinalIgnoreCase)
        If addons Is Nothing Then Return result

        ' Index host sockets by tail (lo que viene tras el prefix "P-" / "P_"). Si un socket
        ' no tiene prefix conocido se indexa por su Name tal cual.
        Dim socketsByTail As New Dictionary(Of String, BSConnectPointReader.ConnectPointInfo)(StringComparer.OrdinalIgnoreCase)
        If host IsNot Nothing Then
            For Each socket In BSConnectPointReader.ReadParents(host)
                Dim tail = StripParentPrefix(socket.Name)
                ' Last-wins on duplicate tails (defensive — vanilla shouldn't have duplicates).
                socketsByTail(tail) = socket
            Next
        End If

        ' Chained mounting: cada addon NIF puede declarar SUS PROPIOS BSConnectPoint::Parents
        ' (sub-sockets que otros addons pueden usar para mountarse encima — patrón confirmado
        ' en Assaultron: el torso chunk expone sockets para que el front/rear armor se mounten
        ' encima del torso y no del skeleton). Acumular en el dict global para que addons
        ' subsiguientes encuentren matches via sub-sockets de addons previos.
        For Each addon In addons
            If addon Is Nothing OrElse addon.Nif Is Nothing Then Continue For
            For Each subSocket In BSConnectPointReader.ReadParents(addon.Nif)
                If String.IsNullOrEmpty(subSocket.Name) Then Continue For
                Dim tail = StripParentPrefix(subSocket.Name)
                socketsByTail(tail) = subSocket
            Next
        Next

        For Each addon In addons
            If addon Is Nothing OrElse String.IsNullOrEmpty(addon.Key) Then Continue For
            Dim label = If(String.IsNullOrEmpty(addon.Label), addon.Key, addon.Label)
            Dim resolution As New MountResolution()

            Dim children = BSConnectPointReader.ReadChildrenNames(addon.Nif)
            resolution.AddonChildren = children

            If children.Count = 0 Then
                resolution.Status = MountResolutionStatus.NoChildren
                result(addon.Key) = resolution
                Continue For
            End If

            ' Try each declared child against the parent index. First match wins (vanilla
            ' chunks declare a single child; defensive vs multi-child addons).
            Dim matched As BSConnectPointReader.ConnectPointInfo = Nothing
            Dim matchedChild As String = ""
            For Each childName In children
                Dim tail = StripChildPrefix(childName)
                If socketsByTail.TryGetValue(tail, matched) Then
                    matchedChild = childName
                    Exit For
                End If
            Next

            If matched IsNot Nothing Then
                resolution.Status = MountResolutionStatus.Resolved
                resolution.MatchedSocket = matched
                resolution.MatchedChildName = matchedChild
            Else
                resolution.Status = MountResolutionStatus.NoMatch
            End If

            result(addon.Key) = resolution
        Next

        Return result
    End Function

    ''' <summary>Strip prefix "P-" / "P_" del nombre del socket parent (case-insens). Si el
    ''' nombre no tiene ese prefix se devuelve tal cual.</summary>
    Private Shared Function StripParentPrefix(name As String) As String
        If String.IsNullOrEmpty(name) Then Return ""
        If name.Length >= 2 AndAlso (
                name.StartsWith("P-", StringComparison.OrdinalIgnoreCase) OrElse
                name.StartsWith("P_", StringComparison.OrdinalIgnoreCase)) Then
            Return name.Substring(2)
        End If
        Return name
    End Function

    ''' <summary>Strip prefix "C-" / "C_" del nombre del child point (case-insens). Si el
    ''' nombre no tiene ese prefix se devuelve tal cual.</summary>
    Private Shared Function StripChildPrefix(name As String) As String
        If String.IsNullOrEmpty(name) Then Return ""
        If name.Length >= 2 AndAlso (
                name.StartsWith("C-", StringComparison.OrdinalIgnoreCase) OrElse
                name.StartsWith("C_", StringComparison.OrdinalIgnoreCase)) Then
            Return name.Substring(2)
        End If
        Return name
    End Function

End Class
