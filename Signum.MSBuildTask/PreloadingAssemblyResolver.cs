using Mono.Cecil;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Linq.Expressions;

namespace Signum.MSBuildTask;

internal class PreloadingAssemblyResolver : DefaultAssemblyResolver
{
    public AssemblyDefinition SystemRuntime { get; private set; }
    public AssemblyDefinition SystemLinqExpressions { get; private set; }
    public AssemblyDefinition SignumUtilities { get; private set; }
    public AssemblyDefinition Signum { get; private set; }

    Dictionary<string, string> assemblyLocations;
    readonly Dictionary<string, AssemblyDefinition> loadedAssemblies = new Dictionary<string, AssemblyDefinition>();

    public PreloadingAssemblyResolver(string[] references)
    {
        this.assemblyLocations = references.ToDictionary(a => Path.GetFileNameWithoutExtension(a));

        //Only the assemblies that are always needed, the rest are loaded on demand by Resolve
        SystemRuntime = LoadIfReferenced("System.Runtime");
        SystemLinqExpressions = LoadIfReferenced("System.Linq.Expressions");
        Signum = LoadIfReferenced("Signum");
        SignumUtilities = LoadIfReferenced("Signum.Utilities");
    }

    public override AssemblyDefinition Resolve(AssemblyNameReference name)
    {
        return Load(name.Name);
    }

    AssemblyDefinition LoadIfReferenced(string assemblyName)
    {
        return assemblyLocations.ContainsKey(assemblyName) ? Load(assemblyName) : null;
    }

    //Opening a dll can be expensive (antivirus on-access scan), so each one is read only once
    AssemblyDefinition Load(string assemblyName)
    {
        if (loadedAssemblies.TryGetValue(assemblyName, out var assembly))
            return assembly;

        assembly = ModuleDefinition.ReadModule(this.assemblyLocations[assemblyName], new ReaderParameters { AssemblyResolver = this }).Assembly;

        loadedAssemblies.Add(assemblyName, assembly);
        this.RegisterAssembly(assembly);

        return assembly;
    }
}
