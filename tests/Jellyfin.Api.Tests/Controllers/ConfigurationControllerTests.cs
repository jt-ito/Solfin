using System;
using System.Linq;
using System.Security.Claims;
using Jellyfin.Api.Constants;
using Jellyfin.Api.Controllers;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Model.Configuration;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using Xunit;

namespace Jellyfin.Api.Tests.Controllers;

public class ConfigurationControllerTests
{
    private static ConfigurationController Create(string role, ServerConfiguration configuration)
    {
        var manager = new Mock<IServerConfigurationManager>();
        manager.Setup(m => m.Configuration).Returns(configuration);
        manager.Setup(m => m.GetConfiguration(It.IsAny<string>())).Returns(new object());
        return new ConfigurationController(manager.Object, Mock.Of<IMediaEncoder>())
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, role)], "test")) }
            }
        };
    }

    [Fact]
    public void GetConfiguration_OnlyAdministratorsGetTheKeys()
    {
        var configuration = new ServerConfiguration { ServerName = "name" };
        var keys = typeof(ServerConfiguration).GetProperties().Where(p => p.Name.EndsWith("ApiKey", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(keys);
        keys.ForEach(k => k.SetValue(configuration, "secret"));

        var forUser = Create(UserRoles.User, configuration).GetConfiguration().Value!;
        Assert.Equal("name", forUser.ServerName);
        Assert.All(keys, k => Assert.Equal(string.Empty, k.GetValue(forUser)));

        var forAdministrator = Create(UserRoles.Administrator, configuration).GetConfiguration().Value!;
        Assert.All(keys, k => Assert.Equal("secret", k.GetValue(forAdministrator)));
    }

    [Theory]
    [InlineData("encoding", true)]
    [InlineData("database", false)]
    [InlineData("Network", false)]
    [InlineData("livetv", false)]
    public void GetNamedConfiguration_UsersOnlyGetTheHarmlessOnes(string key, bool allowed)
    {
        Assert.Equal(!allowed, Create(UserRoles.User, new ServerConfiguration()).GetNamedConfiguration(key).Result is ForbidResult);
        Assert.NotNull(Create(UserRoles.Administrator, new ServerConfiguration()).GetNamedConfiguration(key).Value);
    }
}
