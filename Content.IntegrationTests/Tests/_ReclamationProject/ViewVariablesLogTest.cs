// #Reclamation Project - VV log tests.
#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Content.Client.Administration.UI.Logs;
using Content.IntegrationTests.Tests.Administration.Logs;
using Content.Server._ReclamationProject.Administration;
using Content.Server.Administration.Logs;
using Content.Server.Administration.Managers;
using Content.Shared.Administration.Logs;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Database;
using Robust.Client.ViewVariables;
using Robust.Server.Player;
using Robust.Shared.Console;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Player;
using Robust.Shared.ViewVariables;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>Everything staff do with VV ends up in the admin logs (user, 2026-12-23).</summary>
[TestFixture]
public sealed class ViewVariablesLogTest
{
    [Test]
    public async Task VvUseIsLogged()
    {
        await using var pair = await PoolManager.GetServerClient(AddTests.LogTestSettings);
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var client = pair.Client;
        var em = server.EntMan;
        Assert.That(ViewVariablesHooks.Active, "the engine's VV methods changed: update ViewVariablesHooks.cs");

        ICommonSession player = default!;
        EntityUid mob = default;
        var name = $"VvTarget{Guid.NewGuid():N}";
        await server.WaitPost(() =>
        {
            player = server.ResolveDependency<IPlayerManager>().Sessions.Single();
            mob = em.SpawnEntity("MobHuman", map.GridCoords);
            em.System<MetaDataSystem>().SetEntityName(mob, name);
        });
        await pair.RunTicksSync(5);
        var stamina = em.GetComponent<StaminaComponent>(mob);
        var path = $"/entity/{mob.Id}/Stamina/CritThreshold";
        var admins = server.ResolveDependency<IAdminManager>();
        var clientVv = client.ResolveDependency<IClientViewVariablesManager>();

        // --- Without admin, nothing changes and nothing is logged ---
        Assert.That(admins.IsAdmin(player), Is.False);
        await client.WaitPost(() => _ = clientVv.WriteRemotePath(path, "11"));
        await pair.RunTicksSync(10);
        Assert.That(stamina.CritThreshold, Is.EqualTo(100f), "a non-admin changed a value");
        await server.WaitPost(() => admins.PromoteHost(player));
        await PoolManager.WaitUntil(server, () => admins.IsAdmin(player));
        await pair.RunTicksSync(5);

        // --- The VV window: open a component, change a value ---
        var window = new Window(clientVv);
        object session = default!;
        await client.WaitPost(() => session = window.Open(new ViewVariablesComponentSelector(em.GetNetEntity(mob), typeof(StaminaComponent).FullName!)));
        await pair.RunTicksSync(10);
        session = Result(session);
        object members = default!;
        await client.WaitPost(() => members = window.Members(session));
        await pair.RunTicksSync(10);
        var row = ((ViewVariablesBlobMembers) Result(members)).MemberGroups.SelectMany(g => g.Item2).Single(m => m.Name == "CritThreshold");
        await client.WaitPost(() => window.Modify(session, row.PropertyIndex, 55f));
        await pair.RunTicksSync(10);
        Assert.That(stamina.CritThreshold, Is.EqualTo(55f), "the VV window's change didn't go through");

        // --- Something inside a component, then the whole entity ---
        await client.WaitPost(() => session = window.Open(new ViewVariablesComponentSelector(em.GetNetEntity(mob), typeof(DamageableComponent).FullName!)));
        await pair.RunTicksSync(10);
        session = Result(session);
        await client.WaitPost(() => members = window.Members(session));
        await pair.RunTicksSync(10);
        row = ((ViewVariablesBlobMembers) Result(members)).MemberGroups.SelectMany(g => g.Item2).Single(m => m.Name == "Damage");
        object inside = default!;
        object whole = default!;
        await client.WaitPost(() =>
        {
            var id = (uint) session.GetType().GetProperty("SessionId", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(session)!;
            inside = window.Open(new ViewVariablesSessionRelativeSelector(id, new object[] { new ViewVariablesMemberSelector(row.PropertyIndex) }));
            whole = window.Open(new ViewVariablesEntitySelector(em.GetNetEntity(mob)));
            _ = clientVv.InvokeRemotePath($"/entity/{mob.Id}/MetaData/ToString", "");
        });
        await pair.RunTicksSync(10);
        Result(inside);
        Result(whole);

        // --- Commands ---
        await client.WaitPost(() => _ = clientVv.WriteRemotePath(path, "77"));
        await client.WaitPost(() => _ = clientVv.ReadRemotePath(path));
        await pair.RunTicksSync(10);
        Assert.That(stamina.CritThreshold, Is.EqualTo(77f), "vvwrite didn't go through");
        var console = server.ResolveDependency<IConsoleHost>();
        await server.WaitPost(() =>
        {
            console.ExecuteCommand(player, $"rmcomp {em.GetNetEntity(mob)} Stamina");
            console.ExecuteCommand(null, $"vvread /entity/{mob.Id}/MetaData/EntityName");
        });

        var logs = server.ResolveDependency<IAdminLogManager>();
        var wanted = new[]
        {
            $"{player.Name} opened VV on StaminaComponent on {name}",
            $"{player.Name} opened VV on DamageableComponent.Damage on {name}",
            $"{player.Name} opened VV on {name}",
            $"{player.Name} used vvinvoke /entity/{mob.Id}/MetaData/ToString on {name}",
            $"{player.Name} changed StaminaComponent.CritThreshold on {name}",
            "from 100 to 55 with VV",
            $"{player.Name} used vvwrite {path} 77 on {name}",
            "(was 55, now 77)",
            $"{player.Name} used vvread {path}",
            $"{player.Name} removed component Stamina on {name}",
            "Server console used vvread",
        };
        var found = new List<SharedAdminLog>();
        await PoolManager.WaitUntil(server, async () =>
        {
            found = await logs.CurrentRoundLogs(new LogFilter { Types = new HashSet<LogType> { LogType.ViewVariables }, Search = name });
            return wanted.All(w => found.Any(l => l.Message.Contains(w)));
        }, maxTicks: 600);
        var all = string.Join("\n", found.Select(l => $"{l.Impact} [{l.Players.Length}] {l.Message}"));
        TestContext.Out.WriteLine(all);
        Assert.Multiple(() =>
        {
            foreach (var text in wanted)
                Assert.That(found.Any(l => l.Message.Contains(text)), $"not logged: {text}\n{all}");
            Assert.That(found.Any(l => l.Message.Contains(" 11 ")), Is.False, "a refused attempt was logged as a change");
            Assert.That(found.Where(l => l.Message.StartsWith(player.Name)).All(l => l.Players.Contains(player.UserId.UserId)), "not linked to the admin");
            Assert.That(found.All(l => l.Impact < LogImpact.High), "VV would spam admin chat");
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task VvOnlyButton()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        await pair.Client.WaitAssertion(() =>
        {
            var admin = Guid.NewGuid();
            var other = Guid.NewGuid();
            var control = new AdminLogsControl();
            control.SetPlayers(new Dictionary<Guid, string> { [admin] = "Admin", [other] = "Other" });
            control.SetTypesSelection(new HashSet<LogType> { LogType.Chat, LogType.ViewVariables });
            control.SetLogs(new List<SharedAdminLog>
            {
                new(1, LogType.Chat, LogImpact.Low, DateTime.UtcNow, "Admin said hi", new[] { admin }),
                new(2, LogType.ViewVariables, LogImpact.Medium, DateTime.UtcNow, "Admin changed Pos from (1, 2) to (3, 4) with VV", new[] { admin }),
                new(3, LogType.ViewVariables, LogImpact.Medium, DateTime.UtcNow, "Server console used vvread", Array.Empty<Guid>()),
            });
            int Shown(LogType type) => control.LogsContainer.Children
                .OfType<Content.Client._Misfits.Administration.UI.Logs.AdminLogRow>().Count(r => r.Visible && r.Log.Type == type);

            Assert.That((Shown(LogType.Chat), Shown(LogType.ViewVariables)), Is.EqualTo((1, 1)));
            control.ToggleVvOnly();
            Assert.That(control.ShowingOnlyVv);
            Assert.That((Shown(LogType.Chat), Shown(LogType.ViewVariables)), Is.EqualTo((0, 2)), "VV only");
            var row = control.LogsContainer.Children.OfType<Content.Client._Misfits.Administration.UI.Logs.AdminLogRow>().First(r => r.Log.Id == 2);
            Assert.That(row.MessageLabel.GetMessage(), Does.Contain("from (1, 2) to (3, 4)"), "the values are hidden");
            control.ToggleVvOnly();
            Assert.That((Shown(LogType.Chat), Shown(LogType.ViewVariables)), Is.EqualTo((1, 1)), "going back");
            Assert.That(control.IncludeNonPlayerLogs, Is.False);
            control.Dispose();
        });
        await pair.CleanReturnAsync();
    }

    private static object Result(object task)
    {
        Assert.That(((Task) task).IsCompletedSuccessfully, $"VV didn't answer: {((Task) task).Exception}");
        return task.GetType().GetProperty("Result")!.GetValue(task)!;
    }

    /// <summary>The engine keeps the client half of the VV window internal.</summary>
    private sealed class Window(IClientViewVariablesManager vv)
    {
        private readonly Type _api = typeof(IClientViewVariablesManager).Assembly.GetType("Robust.Client.ViewVariables.IClientViewVariablesManagerInternal")!;

        public object Open(ViewVariablesObjectSelector selector) => _api.GetMethod("RequestSession")!.Invoke(vv, new object[] { selector })!;

        public object Members(object session) => _api.GetMethods().Single(m => m.Name == "RequestData" && m.IsGenericMethod)
            .MakeGenericMethod(typeof(ViewVariablesBlobMembers)).Invoke(vv, new[] { session, new ViewVariablesRequestMembers() })!;

        public void Modify(object session, int index, object value) => _api.GetMethod("ModifyRemote")!
            .Invoke(vv, new[] { session, new object[] { new ViewVariablesMemberSelector(index) }, value, false });
    }
}
