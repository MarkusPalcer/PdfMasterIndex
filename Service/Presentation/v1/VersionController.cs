using System.Reflection;
using Microsoft.AspNetCore.Mvc;

namespace PdfMasterIndex.Service.Presentation.v1;

[ApiController]
public class VersionController : ControllerBase
{
    [HttpGet("/api/v1/version")]
    public ActionResult<VersionInfo> GetVersion()
    {
        var informationalVersion = typeof(VersionController).Assembly
                                                            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
                                                            .InformationalVersion;
        return VersionInfo.FromInformationalVersion(informationalVersion);
    }
}

public sealed record VersionInfo(string Version, string Sha)
{
    public static VersionInfo FromInformationalVersion(string? informationalVersion)
    {
        if (string.IsNullOrWhiteSpace(informationalVersion))
        {
            return new VersionInfo("0.0.0.0-dev", string.Empty);
        }

        var separatorIndex = informationalVersion.IndexOf('+');
        return separatorIndex < 0
            ? new VersionInfo(informationalVersion, string.Empty)
            : new VersionInfo(informationalVersion[..separatorIndex], informationalVersion[(separatorIndex + 1)..]);
    }
}