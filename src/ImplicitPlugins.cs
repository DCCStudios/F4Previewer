namespace FO4Preview;
internal static class ImplicitPlugins
{
    // The masters the game loads before anything a profile lists, in their fixed order.
    internal static readonly string[] Official=["Fallout4.esm","DLCRobot.esm","DLCworkshop01.esm","DLCCoast.esm","DLCworkshop02.esm","DLCworkshop03.esm","DLCNukaWorld.esm","DLCUltraHighResolution.esm"];
    /// <summary>The Creation Club plugins Fallout4.ccc lists, in file order. The game loads the ones that are present
    /// after the official masters, whether or not plugins.txt names them.</summary>
    internal static IEnumerable<string> Read(IEnumerable<string> roots)
    {
        // Only the selected base Data directory identifies a game installation.
        // Overlay mod folders must not introduce another installation's forced plugins.
        string? root=roots.FirstOrDefault();
        if(root==null)return [];
        var data=new DirectoryInfo(Path.TrimEndingDirectorySeparator(root));
        if(!data.Name.Equals("Data",StringComparison.OrdinalIgnoreCase)||data.Parent==null)return [];
        string path=Path.Combine(data.Parent.FullName,"Fallout4.ccc");
        if(!File.Exists(path))return [];
        return File.ReadLines(path).Select(line=>line.Trim()).Where(line=>
            line.Length>0&&!line.StartsWith('#')&&!line.StartsWith(';')&&
            !line.Contains('/')&&!line.Contains('\\')&&!line.Contains(':')&&
            Path.GetExtension(line).ToLowerInvariant() is ".esm" or ".esp" or ".esl")
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }
}
