using FluentAssertions;
using NUnit.Framework;
using PdfMasterIndex.Service.Presentation.v1;

namespace PdfMasterIndex.Service.Tests;

[TestFixture]
public class VersionControllerTests
{
    [Test]
    public void Get_version_returns_the_local_development_version()
    {
        var result = new VersionController().GetVersion();

        result.Value.Should().Be(new VersionInfo("0.0.0.0-dev", string.Empty));
    }

    [Test]
    public void Informational_version_is_split_into_version_and_git_sha()
    {
        var result = VersionInfo.FromInformationalVersion("1.2.3+0123456789abcdef");

        result.Should().Be(new VersionInfo("1.2.3", "0123456789abcdef"));
    }

    [Test]
    public void Informational_version_without_metadata_has_an_empty_sha()
    {
        var result = VersionInfo.FromInformationalVersion("0.0.0.0-dev");

        result.Should().Be(new VersionInfo("0.0.0.0-dev", string.Empty));
    }
}