using System.Numerics;
using Content.Shared._ReclamationProject.Magic;

namespace Content.Server._ReclamationProject.Magic;

/// <summary>
/// #Reclamation Project - a <see cref="MagicOrbitCasterComponent"/> effect is put on its caster when the spell spawns
/// it, so it moves with them, and its knives (or whatever it has) circle them until it ends.
/// </summary>
public sealed class MagicOrbitSystem : EntitySystem
{
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    /// <summary>Puts the effect on the caster and spawns the things that circle them.</summary>
    public void Attach(EntityUid effect, EntityUid caster)
    {
        _transform.SetParent(effect, caster);
        _transform.SetLocalPosition(effect, Vector2.Zero);
        if (!TryComp<MagicOrbitCasterComponent>(effect, out var orbit))
            return;
        for (var i = 0; i < orbit.Count; i++)
        {
            // Children of the effect: they go when it goes.
            var visual = Spawn(orbit.Visual, Transform(effect).Coordinates);
            _transform.SetParent(visual, effect);
            orbit.Visuals.Add(visual);
        }
        Place(orbit);
    }

    private void Place(MagicOrbitCasterComponent orbit)
    {
        for (var i = 0; i < orbit.Visuals.Count; i++)
        {
            if (Deleted(orbit.Visuals[i]))
                continue;
            var a = orbit.Angle + MathF.Tau * i / orbit.Visuals.Count;
            _transform.SetLocalPosition(orbit.Visuals[i], new Vector2(MathF.Cos(a), MathF.Sin(a)) * orbit.Radius);
        }
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var query = EntityQueryEnumerator<MagicOrbitCasterComponent>();
        while (query.MoveNext(out _, out var orbit))
        {
            if (orbit.Visuals.Count == 0)
                continue;
            orbit.Angle += orbit.Spin * frameTime;
            Place(orbit);
        }
    }
}
