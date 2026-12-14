using System.Reflection;
using Acrol.Core;

var version = Assembly.GetExecutingAssembly()
    .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";

Console.WriteLine($"acrol {version} (Station Pack Format {AcrolInfo.SpecVersion})");
Console.WriteLine("No commands are implemented yet.");
return 0;
