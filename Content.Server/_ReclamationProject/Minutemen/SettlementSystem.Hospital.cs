using Content.Server._NC.Trade;
using Content.Server._ReclamationProject.Medical;
using Content.Server.Power.Components;
using Content.Shared.Damage;
using Content.Shared.FixedPoint;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Verbs;

namespace Content.Server._ReclamationProject.Minutemen;

public sealed partial class SettlementSystem
{
    [Dependency] private readonly NcStoreInventorySystem _supplyInventory = default!;
    [Dependency] private readonly NcStoreCurrencySystem _caps = default!;
    [Dependency] private readonly TraumaSystem _trauma = default!;

    private void InitializeHospital() =>
        SubscribeLocalEvent<SettlementHospitalComponent, GetVerbsEvent<Verb>>(OnHospitalVerbs);

    private void OnHospitalVerbs(Entity<SettlementHospitalComponent> hospital, ref GetVerbsEvent<Verb> args)
    {
        if (!args.CanAccess || !args.CanInteract)
            return;
        var patient = args.User;
        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString("mm-hospital-treatment"),
            Act = () => _popup.PopupEntity(Loc.GetString(TreatPatient(hospital, patient)), hospital, patient),
        });
    }

    public string TreatPatient(EntityUid hospital, EntityUid patient)
    {
        if (!HasComp<SettlementHospitalComponent>(hospital) || !Working(hospital) ||
            !TryComp<ApcPowerReceiverComponent>(hospital, out var power) || !power.Powered ||
            !TryComp<ExtensionCableReceiverComponent>(hospital, out var cable) || cable.Provider is not {} provider ||
            !HasComp<SettlementWindPowerComponent>(provider.Owner) || !Working(provider.Owner))
            return "mm-hospital-no-power";

        if (!_interaction.InRangeUnobstructed(patient, hospital) ||
            !TryComp<MobStateComponent>(patient, out var mob) || mob.CurrentState == MobState.Dead ||
            !TryComp<DamageableComponent>(patient, out var body) ||
            body.TotalDamage <= 0 && !_trauma.HasInjuredLimbs(patient, 0.25f) && !_trauma.HasInjuredOrgans(patient))
            return "mm-hospital-no-injury";

        // There is no open vendor session watching changes to the patient's pockets.
        _supplyInventory.InvalidateInventoryCache(patient);
        if (!_caps.TryTakeCurrency(patient, "Caps", 30))
            return "mm-hospital-no-caps";

        var remaining = FixedPoint2.New(50);
        var heal = new DamageSpecifier();
        foreach (var (type, damage) in body.Damage.DamageDict)
        {
            if (damage <= 0)
                continue;
            var amount = FixedPoint2.Min(remaining, damage);
            heal.DamageDict[type] = -amount;
            remaining -= amount;
            if (remaining <= 0)
                break;
        }
        if (!heal.Empty)
            _damage.TryChangeDamage(patient, heal, ignoreResistances: true, interruptsDoAfters: false, doPartDamage: false);
        _trauma.HealInjuredLimbs(patient, 0.25f);
        _trauma.RepairInjuredOrgans(patient, 25);
        return "mm-hospital-treated";
    }
}
