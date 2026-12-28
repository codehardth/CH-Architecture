"""Run a separate consumer project with only the adapter reference and normal app configuration."""
import json
from pathlib import Path
import shutil
import subprocess
import tempfile
from xml.sax.saxutils import escape

adapter = Path("Adapter/Boundary.AspNetCore.csproj").resolve()
with tempfile.TemporaryDirectory() as temp:
    root = Path(temp)
    shutil.copy("global.json", root)
    (root / "Consumer.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk.Web">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
  </PropertyGroup>
  <ItemGroup><ProjectReference Include="{escape(str(adapter))}" /></ItemGroup>
</Project>""")
    (root / "Program.cs").write_text("""
using AuthenticationBoundary.AspNetCore;
using System.Text.Json;
using System.Text.Json.Serialization;

var builder = WebApplication.CreateBuilder(Array.Empty<string>());
builder.Logging.ClearProviders();
builder.Services.AddAuthentication("Shop").AddJwtBearer("Shop", o =>
{
    o.Authority = "https://shop.example.invalid/realms/do-not-log";
    o.Audience = "shop-canary";
    o.TokenValidationParameters.ValidateIssuerSigningKey = true;
});
builder.Services.AddAuthorization();
await using var app = builder.Build();
app.MapGet("/stock", Stock.Read).RequireAuthorization();
app.MapGet("/live", Stock.Live).AllowAnonymous();
var report = await Inspector.InspectAsync(app);
Console.Write(JsonSerializer.Serialize(report, new JsonSerializerOptions
    { Converters = { new JsonStringEnumConverter() } }));

static class Stock
{
    public static string Read() => "ok";
    public static string Live() => "up";
}
""")
    subprocess.run(["dotnet", "build", "-c", "Release", "-m:1"], check=True, cwd=root, timeout=180)

    def run():
        output = subprocess.run(["dotnet", "bin/Release/net10.0/Consumer.dll"], cwd=root, text=True,
                                capture_output=True, check=True, timeout=30)
        if output.stderr or any(v in output.stdout for v in ["do-not-log", "shop-canary"]):
            raise AssertionError("Unnecessary disclosure")
        return json.loads(output.stdout)

    config = root / "architecture.yaml"
    if config.exists():
        raise AssertionError("Unexpected policy file")
    result = run()
    endpoints = {e["Route"]["Endpoint"]: e for e in result["Endpoints"]}
    if set(endpoints) != {"GET /live", "GET /stock"} or endpoints["GET /stock"]["Verdict"] != "Configured":
        raise AssertionError("Unexpected consumer inventory")
    if endpoints["GET /stock"]["Route"]["Schemes"][0]["Name"] != "Shop":
        raise AssertionError("Wrong default scheme")
    if endpoints["GET /live"]["Findings"][0]["Code"] != "AllowAnonymous":
        raise AssertionError("Unreported anonymous endpoint")
    if config.exists():
        raise AssertionError("Inspector generated a policy file")
    config.write_text("invalid: [")
    if result != run():
        raise AssertionError("The adapter unexpectedly depends on a policy file")
    print("Verified an independent app without YAML and with an unrelated invalid YAML file.")
