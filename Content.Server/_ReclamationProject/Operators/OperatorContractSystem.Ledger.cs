using Content.Shared._Misfits.Currency.Components;
using Content.Shared._ReclamationProject.Operators;
using Content.Shared.GameTicking;
using Content.Shared.Mind;
using Content.Shared.Roles.Jobs;
using Robust.Server.GameObjects;
using Robust.Shared.Player;

namespace Content.Server._ReclamationProject.Operators;

public sealed partial class OperatorContractSystem
{
    [Dependency] private readonly UserInterfaceSystem _ui = default!;
    [Dependency] private readonly SharedMindSystem _minds = default!;
    [Dependency] private readonly SharedJobSystem _jobs = default!;

    private const int PageSize = 6;
    private readonly Dictionary<int, OperatorAgreement> _contracts = new();
    private int _nextNumber;

    private void InitializeLedger()
    {
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => _contracts.Clear());
        SubscribeLocalEvent<OperatorContractIssuerComponent, OperatorOpenLedgerEvent>(OpenLedger);
        SubscribeLocalEvent<OperatorContractIssuerComponent, OperatorLedgerRequest>(OnLedgerRequest);
    }

    private bool CanManage(EntityUid user)
        => TryComp<OperatorContractIssuerComponent>(user, out var role) && role.LedgerAccess &&
           _mob.IsAlive(user) && _minds.TryGetMind(user, out var mind, out _) &&
           _jobs.MindTryGetJob(mind, out _, out var job) &&
           job.ID is "OperatorsWraith" or "OperatorsSpirit" or "OperatorsSpectre";

    private void OpenLedger(EntityUid uid, OperatorContractIssuerComponent role, OperatorOpenLedgerEvent args)
    {
        if (args.Handled || args.Performer != uid || !CanManage(uid))
            return;

        args.Handled = true;
        role.Archive = false;
        role.Page = 0;
        ShowLedger(uid, role);
        _ui.TryOpenUi(uid, OperatorLedgerKey.Key, uid);
    }

    private void RefreshLedgers()
    {
        var query = EntityQueryEnumerator<OperatorContractIssuerComponent>();
        while (query.MoveNext(out var uid, out var role))
        {
            if (!role.LedgerAccess || !_ui.IsUiOpen(uid, OperatorLedgerKey.Key, uid))
                continue;

            if (CanManage(uid))
                ShowLedger(uid, role);
            else
                _ui.CloseUi(uid, OperatorLedgerKey.Key);
        }
    }

    private string LedgerStatus(OperatorAgreement contract)
    {
        var status = contract.Complete ? "operators-ledger-paid" :
            contract.CancelledBy != null ? contract.Client == null ? "operators-ledger-voided" : "operators-ledger-refunded" :
            contract.Client == null ? "operators-ledger-offered" : "operators-ledger-held";
        return Loc.GetString(status, ("id", contract.Number), ("amount", contract.Price));
    }

    private void ShowLedger(EntityUid uid, OperatorContractIssuerComponent role)
    {
        var current = _contracts.Values.Count(c => !c.Closed);
        var finished = _contracts.Count - current;
        var pages = Math.Max(1, ((role.Archive ? finished : current) + PageSize - 1) / PageSize);
        role.Page = Math.Clamp(role.Page, 0, pages - 1);
        var rows = _contracts.Values.Where(c => c.Closed == role.Archive)
            .OrderByDescending(c => c.Number).Skip(role.Page * PageSize).Take(PageSize)
            .Select(c =>
            {
                var parties = Loc.GetString("operators-ledger-parties", ("issuer", c.Signature),
                    ("client", c.Client == null ? Loc.GetString("operators-ledger-none") : c.ClientName));
                if (c.CancelledBy != null)
                    parties += "  •  " + Loc.GetString("operators-ledger-by", ("name", c.CancelledBy));
                return new OperatorLedgerRow(c.Number, LedgerStatus(c), parties, c.Job, c.Client != null);
            }).ToArray();
        _ui.SetUiState(uid, OperatorLedgerKey.Key, new OperatorLedgerState(role.Archive, role.Page, pages,
            current, finished, rows));
    }

    private void OnLedgerRequest(EntityUid uid, OperatorContractIssuerComponent role, OperatorLedgerRequest msg)
    {
        if (msg.Actor != uid || !CanManage(uid) || !_ui.IsUiOpen(uid, OperatorLedgerKey.Key, uid))
            return;

        if (msg.CancelId == 0)
        {
            role.Archive = msg.Archive;
            role.Page = msg.Page;
            ShowLedger(uid, role);
            return;
        }

        if (!_contracts.TryGetValue(msg.CancelId, out var contract) || contract.Closed ||
            !TryComp<ActorComponent>(uid, out var actor))
            return;

        var session = actor.PlayerSession;
        var client = contract.Client;
        var question = client == null ? Loc.GetString("operators-ledger-confirm-void", ("id", contract.Number)) :
            Loc.GetString("operators-ledger-confirm-refund", ("id", contract.Number),
                ("client", contract.ClientName), ("amount", contract.Price));
        _dialog.OpenConfirmationDialog(session, Loc.GetString("operators-ledger-title"),
            Loc.GetString(client == null ? "operators-ledger-void" : "operators-ledger-refund"),
            Loc.GetString("operators-ledger-keep"), () =>
            {
                // A competing cancellation, acceptance, payout or round restart invalidates this prompt.
                if (session.AttachedEntity != uid || !CanManage(uid) ||
                    !_contracts.TryGetValue(contract.Number, out var active) || active != contract ||
                    contract.Closed || contract.Client != client)
                    return;

                if (!contract.TryCancel(client, Name(uid), TryRefund))
                {
                    _popup.PopupEntity(Loc.GetString("operators-ledger-unavailable"), uid, uid);
                    return;
                }

                var notice = LedgerStatus(contract);
                _popup.PopupEntity(notice, uid, uid);
                if (client is { } payer && payer != uid && Exists(payer))
                    _popup.PopupEntity(notice, payer, payer);
                if (contract.Issuer is { } issuer && issuer != uid && Exists(issuer))
                    _popup.PopupEntity(notice, issuer, issuer);
                RefreshLedgers();
            }, () => { }, body: question + "\n" + contract.Job);
    }

    private bool TryRefund(OperatorAgreement contract)
    {
        if (contract.PayerId == null || contract.PayerCharacter == null)
            return false;

        // A replacement body is valid only for the original account and character.
        EntityUid? target = null;
        var wallets = AllEntityQuery<PersistentCurrencyComponent>();
        while (wallets.MoveNext(out var uid, out var wallet))
        {
            if (!wallet.Loaded || wallet.UserId != contract.PayerId ||
                wallet.CharacterName != contract.PayerCharacter || TerminatingOrDeleted(uid))
                continue;

            if (target != null)
                return false;
            target = uid;
        }

        return target is { } recipient && _currency.TryAdjustContractBottlecaps(recipient, contract.Price);
    }
}
