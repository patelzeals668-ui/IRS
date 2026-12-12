using PlantReport.Server.Auth;

namespace PlantReport.Tests;

public class UserStoreTests
{
    [Fact]
    public void LoginSucceedsWithCorrectPasswordOnly()
    {
        using var data = new TempAppData();
        var users = new UserStore(data.Db);
        users.Create("op1", "Operator 1", Roles.Viewer, "Secret123!");
        Assert.Equal(LoginOutcome.Success, users.CheckLogin("op1", "Secret123!").Outcome);
        Assert.Equal(LoginOutcome.InvalidCredentials, users.CheckLogin("op1", "wrong-password").Outcome);
        Assert.Equal(LoginOutcome.InvalidCredentials, users.CheckLogin("nobody", "Secret123!").Outcome);
    }

    [Fact]
    public void RepeatedFailuresLockTheAccount()
    {
        using var data = new TempAppData();
        var users = new UserStore(data.Db);
        users.Create("op1", "Operator 1", Roles.Viewer, "Secret123!");
        for (var i = 0; i < 5; i++) users.CheckLogin("op1", "bad");
        Assert.Equal(LoginOutcome.LockedOut, users.CheckLogin("op1", "Secret123!").Outcome);
    }

    [Fact]
    public void ShortPasswordsAreRejected() => Assert.NotNull(UserStore.ValidatePassword("short"));
}
