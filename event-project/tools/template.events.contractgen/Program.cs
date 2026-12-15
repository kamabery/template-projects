using template.events.contractgen;

// template.events.contractgen <asyncapi.yaml> <output.cs>, run by Contracts.targets before a compile.
if (args is not [var spec, var output])
{
    Console.Error.WriteLine("usage: template.events.contractgen <asyncapi.yaml> <output.cs>");
    return 2;
}

try
{
    File.WriteAllText(output, ContractGenerator.Generate(spec));
    return 0;
}
catch (InvalidSpecException e)
{
    // MSBuild's canonical error format, so the build reports the spec file rather than a bare exit code.
    Console.Error.WriteLine($"{spec} : error EVT001: {e.Message}");
    return 1;
}
