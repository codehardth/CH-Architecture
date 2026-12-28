"""Build a separate application. Auto-discovery needs no policy file or route manifest."""
import json
from pathlib import Path
import shutil
import subprocess
import tempfile
from xml.sax.saxutils import escape

adapter = Path("Adapter/Coverage.AspNetCore.csproj").resolve()
demo = Path("bin/Release/net10.0/Iam02.dll").resolve()
example = Path("conventions.example.yaml").resolve()
with tempfile.TemporaryDirectory() as tmp:
    root = Path(tmp)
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
using AuthorizationCoverage.AspNetCore;
using System.Text.Json;

var builder = WebApplication.CreateBuilder(Array.Empty<string>());
builder.Logging.ClearProviders();
builder.Services.AddAuthentication("Shop").AddJwtBearer("Shop", o =>
{
    o.Authority = "https://shop.example.invalid/realms/stock";
    o.Audience = "shop";
    o.TokenValidationParameters.ValidateIssuerSigningKey = true;
});
builder.Services.AddAuthorization(o =>
{
    o.AddPolicy("view", p => p.RequireClaim("permission", "stock.read"));
    o.AddPolicy("profile", p => p.RequireClaim("private", "sensitive-canary"));
});
await using var app = builder.Build();
var group = app.MapGroup("/v2").RequireAuthorization();
group.MapGet("/stock", () => "stock").RequireAuthorization("view");
group.MapGet("/profile", () => "me").RequireAuthorization("profile");
group.MapPost("/stock", () => "post");
group.MapGet("/live", () => "ok").AllowAnonymous();
var report = await Inspector.InspectAsync(app);
var snapshot = await Inspector.DiscoverAsync(app);
Console.Write(JsonSerializer.Serialize(new { report, snapshot }));
""")
    subprocess.run(["dotnet", "build", "-c", "Release", "-m:1"], cwd=root, check=True, timeout=180)

    def run(program, *args, code=0):
        output = subprocess.run(["dotnet", program, *args], cwd=root, capture_output=True, text=True, timeout=45)
        if output.returncode != code or output.stderr or "sensitive-canary" in output.stdout:
            raise AssertionError("Unexpected process result or disclosure")
        return json.loads(output.stdout)

    dll = "bin/Release/net10.0/Consumer.dll"
    before = run(dll)
    expected = {"GET /v2/stock": "RestrictionObserved", "POST /v2/stock": "AuthenticatedOnly",
                "GET /v2/live": "AllowAnonymous", "GET /v2/profile": "UnmodelledRequirement"}
    if {d["Endpoint"]: d["Code"] for d in before["report"]["Endpoints"]} != expected:
        raise AssertionError("Unexpected discovery results")
    default = run(demo)
    config = root / "architecture.yaml"
    if config.exists():
        raise AssertionError("Generated a policy file")
    config.write_text("invalid: [sensitive-canary")
    if before != run(dll) or default != run(demo):
        raise AssertionError("Implicit file dependency")
    if run(demo, "--conventions", config, code=2)["verdict"] != "CheckFailed":
        raise AssertionError("Explicit invalid rules must fail")
    checked = run(demo, "--conventions", example)
    if default["snapshot"] != checked["snapshot"] or checked["report"]["verdict"] != "Block":
        raise AssertionError("Convention did not evaluate the same evidence")
    print("Verified independent consumer, zero configuration and explicit YAML behavior.")
