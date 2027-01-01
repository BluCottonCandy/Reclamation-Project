using System.Reflection;
using HarmonyLib;
using Robust.Server.Console;
using Robust.Shared.Network;
using Robust.Shared.Network.Messages;
using Robust.Shared.ViewVariables;

namespace Content.Server._ReclamationProject.Administration;

/// <summary>
/// #Reclamation Project - the engine doesn't tell content about VV (View Variables) edits, so these Harmony hooks watch
/// its message handlers and pass what happened to <see cref="ViewVariablesLogSystem"/>. They only watch: a problem in
/// here is logged and VV itself carries on as normal.
/// </summary>
public static class ViewVariablesHooks
{
    private static Harmony? _harmony;
    private static ISawmill? _log;

    /// <summary>True once every VV message is being watched.</summary>
    public static bool Active { get; private set; }

    public static void Apply(ISawmill log)
    {
        if (_harmony != null)
            return;

        _log = log;
        _harmony = new Harmony("reclamation.vv-logs");
        try
        {
            var manager = typeof(IConGroupController).Assembly.GetType("Robust.Server.ViewVariables.ServerViewVariablesManager");
            Active = manager != null
                && Patch(AccessTools.Method(manager, "_msgReqSession"), nameof(OpenPrefix), nameof(OpenPostfix))
                && Patch(AccessTools.Method(manager, "_msgModifyRemote"), nameof(ModifyPrefix), nameof(ModifyPostfix))
                && Patch(AccessTools.Method(manager, "_msgCloseSession"), null, nameof(ClosePostfix))
                && Patch(AccessTools.Method(manager.BaseType, "ReadRemotePathRequest"), nameof(ReadPrefix), null)
                && Patch(AccessTools.Method(manager.BaseType, "WriteRemotePathRequest"), nameof(WritePrefix), nameof(WritePostfix))
                && Patch(AccessTools.Method(manager.BaseType, "InvokeRemotePathRequest"), nameof(InvokePrefix), null);
        }
        catch (Exception e)
        {
            log.Error($"Couldn't hook VV: {e}");
        }

        if (Active)
            log.Info("VV admin logs active.");
        else
            log.Error("VV ADMIN LOGS INCOMPLETE - some VV use won't be logged. The engine methods probably changed; update ViewVariablesHooks.cs.");
    }

    private static bool Patch(MethodInfo? target, string? prefix, string? postfix)
    {
        if (target == null)
            return false;

        _harmony!.Patch(target,
            prefix == null ? null : new HarmonyMethod(typeof(ViewVariablesHooks), prefix),
            postfix == null ? null : new HarmonyMethod(typeof(ViewVariablesHooks), postfix));
        return true;
    }

    private static void Try(Action<ViewVariablesLogSystem> action)
    {
        try
        {
            if (IoCManager.Resolve<IEntitySystemManager>().TryGetEntitySystem<ViewVariablesLogSystem>(out var system))
                action(system);
        }
        catch (Exception e)
        {
            _log?.Error($"Couldn't log a VV action: {e}");
        }
    }

    private static object? Prop(object message, string name)
        => AccessTools.Property(message.GetType(), name)?.GetValue(message);

    // A new session only exists if the request was allowed, and it takes the next session id.
    private static void OpenPrefix(uint ____nextSessionId, out uint __state) => __state = ____nextSessionId;

    private static void OpenPostfix(object __instance, MsgViewVariablesReqSession message, uint ____nextSessionId, uint __state)
    {
        if (____nextSessionId != __state)
            Try(s => s.Opened(__instance, message.MsgChannel, __state, message.Selector));
    }

    private static void ModifyPrefix(object __instance, MsgViewVariablesModifyRemote message, out ViewVariablesLogSystem.Edit? __state)
    {
        ViewVariablesLogSystem.Edit? edit = null;
        Try(s => edit = s.BeforeEdit(__instance, message.MsgChannel, message.SessionId, message.PropertyIndex));
        __state = edit;
    }

    private static void ModifyPostfix(MsgViewVariablesModifyRemote message, ViewVariablesLogSystem.Edit? __state)
    {
        if (__state != null)
            Try(s => s.AfterEdit(__state, message.Value));
    }

    private static void ClosePostfix(object __instance, MsgViewVariablesCloseSession message)
        => Try(s => s.Closed(__instance, message.SessionId));

    private static void ReadPrefix(object req)
        => Try(s => s.PathRead(((NetMessage) req).MsgChannel, (string) Prop(req, "Path")!, (Guid) Prop(req, "Session")!));

    private static void WritePrefix(object req, out string? __state)
    {
        string? old = null;
        Try(s => old = s.ReadPath((string) Prop(req, "Path")!));
        __state = old;
    }

    private static void WritePostfix(object req, string? __state)
        => Try(s => s.PathWritten(((NetMessage) req).MsgChannel, (string) Prop(req, "Path")!, (string?) Prop(req, "Value"),
            (Guid) Prop(req, "Session")!, __state));

    private static void InvokePrefix(object req)
        => Try(s => s.PathInvoked(((NetMessage) req).MsgChannel, (string) Prop(req, "Path")!, (string?) Prop(req, "Value"),
            (Guid) Prop(req, "Session")!));
}
