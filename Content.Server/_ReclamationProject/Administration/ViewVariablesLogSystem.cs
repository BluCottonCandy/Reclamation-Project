using System.Collections;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Content.Server.Administration.Logs;
using Content.Shared.Database;
using HarmonyLib;
using Robust.Server.Console;
using Robust.Server.Player;
using Robust.Shared.Console;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.ViewVariables;

namespace Content.Server._ReclamationProject.Administration;

/// <summary>
/// #Reclamation Project - writes everything staff do with VV (View Variables) to the admin logs (user, 2026-12-23):
/// what they opened, every value they changed (old and new), the vvread / vvwrite / vvinvoke commands, and components
/// added or removed. The VV window is watched by <see cref="ViewVariablesHooks"/>.
/// Changes are Medium impact on purpose: High would also post each one in admin chat.
/// </summary>
public sealed class ViewVariablesLogSystem : EntitySystem
{
    [Dependency] private readonly IAdminLogManager _adminLog = default!;
    [Dependency] private readonly IConGroupController _permissions = default!;
    [Dependency] private readonly IConsoleHost _console = default!;
    [Dependency] private readonly IPlayerManager _players = default!;
    [Dependency] private readonly IViewVariablesManager _vv = default!;

    private const int MaxValueLength = 300;
    private const int MaxListItems = 10;

    /// <summary>What each open VV window is looking at.</summary>
    private readonly Dictionary<uint, Target> _open = new();

    private sealed record Target(string What, EntityUid? Entity);

    /// <summary>A change that is about to happen.</summary>
    public sealed class Edit
    {
        public ICommonSession Admin = default!;
        public object Session = default!;
        public object[] Index = default!;
        public string What = default!;
        public EntityUid? Entity;
        public string Old = default!;
    }

    public override void Initialize()
    {
        base.Initialize();
        _console.AnyCommandExecuted += OnCommand;
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _console.AnyCommandExecuted -= OnCommand;
        _open.Clear();
    }

    // ---------------------------------------------------------------- The VV window

    public void Opened(object manager, INetChannel channel, uint id, ViewVariablesObjectSelector selector)
    {
        if (Session(manager, id) is not { } session || !_players.TryGetSessionByChannel(channel, out var admin))
            return;

        var target = Describe(session, selector);
        _open[id] = target;
        Write(LogImpact.Low, admin, $"opened VV on {target.What}", target.Entity, "");
    }

    public void Closed(object manager, uint id)
    {
        if (Session(manager, id) == null)
            _open.Remove(id);
    }

    public Edit? BeforeEdit(object manager, INetChannel channel, uint id, object[] index)
    {
        if (Session(manager, id) is not { } session || !_players.TryGetSessionByChannel(channel, out var admin)
            || Get<NetUserId>(session, "PlayerUser") != admin.UserId)
            return null;

        var target = _open.GetValueOrDefault(id) ?? Describe(session, null);
        return new Edit
        {
            Admin = admin,
            Session = session,
            Index = index,
            What = Join(target.What, Member(session, index)),
            Entity = target.Entity,
            Old = Show(Value(session, index)),
        };
    }

    public void AfterEdit(Edit edit, object? sent)
    {
        var now = Show(Value(edit.Session, edit.Index));
        if (now == edit.Old)
            Write(LogImpact.Medium, edit.Admin, $"set {edit.What}", edit.Entity, $" to {Show(sent)} with VV (it was and still is {now})");
        else
            Write(LogImpact.Medium, edit.Admin, $"changed {edit.What}", edit.Entity, $" from {edit.Old} to {now} with VV");
    }

    private Target Describe(object session, ViewVariablesObjectSelector? selector)
    {
        var obj = Get<object>(session, "Object");
        switch (selector)
        {
            case ViewVariablesSessionRelativeSelector inside when _open.TryGetValue(inside.SessionId, out var parent):
                var from = Session(Get<object>(session, "Host"), inside.SessionId);
                return obj is not IComponent && obj is not EntityUid && obj is not NetEntity
                    ? new Target(Join(parent.What, from == null ? "" : Member(from, inside.PropertyIndex)), parent.Entity)
                    : Describe(session, null);
            case ViewVariablesPathSelector path when obj is not IComponent:
                return new Target(path.Path, PathEntity(path.Path));
        }

        return obj switch
        {
            IComponent component => new Target(component.GetType().Name, component.Owner),
            NetEntity net => new Target("", GetEntity(net)),
            EntityUid uid => new Target("", uid),
            _ => new Target(obj.GetType().Name, null),
        };
    }

    private static string Join(string what, string member)
    {
        if (what.Length == 0 || member.Length == 0)
            return what + member;
        return member[0] == '[' ? what + member : $"{what}.{member}";
    }

    /// <summary>The name of the value a VV window row points at.</summary>
    private static string Member(object session, object[] index)
    {
        var name = "";
        foreach (var part in index)
        {
            switch (part)
            {
                case ViewVariablesMemberSelector member:
                    foreach (var trait in Get<IEnumerable>(session, "_traits"))
                    {
                        if (AccessTools.Field(trait.GetType(), "_members")?.GetValue(trait) is IList members && member.Index < members.Count)
                            name += ((MemberInfo) members[member.Index]!).Name;
                    }
                    break;
                case ViewVariablesEnumerableIndexSelector item:
                    name += $"[{item.Index}]";
                    break;
                case ViewVariablesTupleIndexSelector item:
                    name += $"[{item.Index}]";
                    break;
                case ViewVariablesSelectorKeyValuePair pair:
                    name += pair.Key ? "[key]" : "[value]";
                    break;
            }
        }

        return name;
    }

    private static object? Value(object session, object[] index)
    {
        var args = new object?[] { index, null };
        AccessTools.Method(session.GetType(), "TryGetRelativeObject").Invoke(session, args);
        return args[1];
    }

    private static object? Session(object manager, uint id)
        => ((IDictionary) AccessTools.Field(manager.GetType(), "_sessions").GetValue(manager)!)[id];

    private static T Get<T>(object from, string name)
    {
        var type = from.GetType();
        return (T) (AccessTools.Property(type, name)?.GetValue(from) ?? AccessTools.Field(type, name).GetValue(from)!);
    }

    // ---------------------------------------------------------------- vvread / vvwrite / vvinvoke

    public string ReadPath(string path)
    {
        try
        {
            return Show(_vv.ReadPath(path));
        }
        catch (Exception)
        {
            return "?"; // The path doesn't exist, or can't be read.
        }
    }

    public void PathRead(INetChannel channel, string path, Guid client)
    {
        if (Allowed(channel, "vvread") is { } admin)
            Write(LogImpact.Low, admin, $"used vvread {path}", PathEntity(path), OnClient(client));
    }

    public void PathWritten(INetChannel channel, string path, string? value, Guid client, string? old)
    {
        if (Allowed(channel, "vvwrite") is not { } admin)
            return;

        // With a player given, the value is changed in that player's game, not on the server.
        var result = OnClient(client) is { Length: > 0 } where ? where : $" (was {old}, now {ReadPath(path)})";
        Write(LogImpact.Medium, admin, $"used vvwrite {path} {Short(value ?? "null")}", PathEntity(path), result);
    }

    public void PathInvoked(INetChannel channel, string path, string? arguments, Guid client)
    {
        if (Allowed(channel, "vvinvoke") is { } admin)
            Write(LogImpact.Medium, admin, $"used vvinvoke {path} {Short(arguments ?? "")}".TrimEnd(), PathEntity(path), OnClient(client));
    }

    private ICommonSession? Allowed(INetChannel channel, string command)
        => _players.TryGetSessionByChannel(channel, out var admin) && _permissions.CanCommand(admin, command) ? admin : null;

    private string OnClient(Guid client)
        => client != Guid.Empty && _players.TryGetSessionById(new NetUserId(client), out var player) ? $" in {player.Name}'s game" : "";

    /// <summary>Paths look like /entity/123/Stamina/CritThreshold.</summary>
    private EntityUid? PathEntity(string path)
    {
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length > 1 && parts[0] == "entity" && int.TryParse(parts[1], out var id) && Exists(new EntityUid(id))
            ? new EntityUid(id)
            : null;
    }

    // Commands run on the server itself: from its console, through sudo, or the VV window's add / remove component buttons.
    private void OnCommand(IConsoleShell shell, string name, string argStr, string[] args)
    {
        switch (name)
        {
            case "vvread" or "vvwrite" or "vvinvoke" when args.Length > 0:
                var old = name == "vvwrite" ? $" (was {ReadPath(args[0])})" : "";
                Write(name == "vvread" ? LogImpact.Low : LogImpact.Medium, shell.Player, $"used {Short(argStr)}", PathEntity(args[0]), old);
                break;
            case "addcomp" or "rmcomp" when args.Length > 1:
                EntityUid? target = NetEntity.TryParse(args[0], out var net) && TryGetEntity(net, out var uid) ? uid : null;
                Write(LogImpact.Medium, shell.Player, $"{(name == "addcomp" ? "added" : "removed")} component {args[1]}", target, $" with {name}");
                break;
        }
    }

    // ---------------------------------------------------------------- Writing it down

    private void Write(LogImpact impact, ICommonSession? admin, string did, EntityUid? on, string result)
    {
        did = did.TrimEnd();
        // "opened VV on" already ends in "on" when the whole entity was opened.
        var link = did.EndsWith(" on") ? "" : "on ";
        if (admin != null && on is { } target)
            _adminLog.Add(LogType.ViewVariables, impact, $"{admin:player} {did:action} {link}{ToPrettyString(target):target}{result:result}");
        else if (admin != null)
            _adminLog.Add(LogType.ViewVariables, impact, $"{admin:player} {did:action}{result:result}");
        else if (on is { } entity)
            _adminLog.Add(LogType.ViewVariables, impact, $"Server console {did:action} {link}{ToPrettyString(entity):target}{result:result}");
        else
            _adminLog.Add(LogType.ViewVariables, impact, $"Server console {did:action}{result:result}");
    }

    public string Show(object? value)
    {
        switch (value)
        {
            case null:
                return "null";
            case string text:
                return $"\"{Short(text)}\"";
            case EntityUid uid:
                return ToPrettyString(uid).ToString();
            case NetEntity net:
                return ToPrettyString(GetEntity(net)).ToString();
            case IPrototype prototype:
                return prototype.ID;
            case ViewVariablesBlobMembers.PrototypeReferenceToken token:
                return token.ID ?? "null";
            case IFormattable number:
                return Short(number.ToString(null, CultureInfo.InvariantCulture) ?? "null");
        }

        // Only real collections: other enumerables may do work, or never end, when walked.
        var type = value.GetType();
        if (value is IEnumerable list && (value is ICollection
            || type.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(ICollection<>))))
        {
            var items = list.Cast<object?>().Take(MaxListItems + 1).Select(i => i is IEnumerable and not string ? i.ToString() : Show(i)).ToList();
            var more = items.Count > MaxListItems ? ", ..." : "";
            return Short($"[{string.Join(", ", items.Take(MaxListItems))}{more}]");
        }

        return Short(value.ToString() ?? type.Name);
    }

    private static string Short(string text)
        => text.Length <= MaxValueLength ? text : text[..MaxValueLength] + "...";
}
