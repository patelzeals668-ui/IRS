using PlantReport.Desktop.Services;

namespace PlantReport.Tests;

public class DesktopBackendContractTests
{
    [Theory]
    [InlineData("http://127.0.0.1:5080/", true)]
    [InlineData("http://127.0.0.1:5080/reports?format=pdf", true)]
    [InlineData("http://127.0.0.1:5080@elsewhere.example/", false)]
    [InlineData("http://user@127.0.0.1:5080/", false)]
    [InlineData("http://127.0.0.1:5081/", false)]
    [InlineData("http://localhost:5080/", false)]
    [InlineData("https://127.0.0.1:5080/", false)]
    [InlineData("file:///C:/PlantReport/index.html", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData(null, false)]
    public void OnlyTheConfiguredOriginIsTrusted(string? address, bool trusted) =>
        Assert.Equal(trusted, DesktopBackendContract.IsSameOrigin(new Uri("http://127.0.0.1:5080/"), address));

    [Theory]
    [InlineData("0.1.0", true)]
    [InlineData("0.0.9", false)]
    [InlineData("0.1.1", false)]
    [InlineData("0.1.0-preview", false)]
    public void DesktopRequiresTheMatchingServiceVersion(string serviceVersion, bool compatible) =>
        Assert.Equal(compatible, DesktopBackendContract.IsCompatibleVersion("0.1.0", serviceVersion));

    [Theory]
    [InlineData("blob:http://127.0.0.1:5080/1234", true)]
    [InlineData("blob:http://localhost:5080/1234", false)]
    [InlineData("blob:https://example.com/1234", false)]
    [InlineData("http://127.0.0.1:5080/1234", false)]
    public void OnlyApplicationBlobsAreTrusted(string address, bool trusted) =>
        Assert.Equal(trusted, DesktopBackendContract.IsApplicationBlob(new Uri("http://127.0.0.1:5080/"), address));
}
