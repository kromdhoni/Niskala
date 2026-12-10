using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

var dir = args.Length > 0 ? args[0] : Directory.GetCurrentDirectory();
Console.WriteLine($"Scanning: {dir}");
Console.WriteLine();

foreach (var path in Directory.GetFiles(dir, "*.dll", SearchOption.TopDirectoryOnly))
{
    try
    {
        using var fs = File.OpenRead(path);
        using var pe = new PEReader(fs);
        var md = pe.GetMetadataReader();
        foreach (var handle in md.AssemblyReferences)
        {
            var r = md.GetAssemblyReference(handle);
            var name = md.GetString(r.Name);
            if (name == "System.Reflection.Metadata")
            {
                Console.WriteLine($"{Path.GetFileName(path)} -> System.Reflection.Metadata v{r.Version}");
            }
        }
    }
    catch { }
}
Console.WriteLine("Done.");
