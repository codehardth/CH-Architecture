if (args is ["--keycloak"]) return await KeycloakProbe.Verify();
if (args.Length == 0)
{
    using var tokens = new Tokens();
    await using var app = new Sample(Tokens.Issuer, tokens.Keys, fallback: true);
    Console.Write(Experiment.Json(await app.Inspect()));
    return 0;
}
if (args is ["--check"] or ["--write"])
{
    await Experiment.Run(args[0] == "--write");
    return 0;
}
Console.Error.WriteLine("Use no arguments for the sample report, --check or --write");
return 2;
