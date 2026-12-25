using System.Numerics;
using Content.Client.Stylesheets;
using Content.Shared._ReclamationProject.EnergyWeapons;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Client._ReclamationProject.EnergyWeapons;

/// <summary>#Reclamation Project - how hot the gun in your hand is, next to its ammo. Guns without parts never overheat, so they don't show it.</summary>
public sealed class EnergyHeatStatus : Control
{
    private static readonly SoundSpecifier ReadySound = new SoundPathSpecifier("/Audio/Weapons/click.ogg");
    private static readonly Color Cool = Color.FromHex("#6fe08a");
    private static readonly Color Warm = Color.FromHex("#ffc94d");
    private static readonly Color Hot = Color.FromHex("#ff4d3d");

    private readonly Entity<EnergyWeaponComponent> _gun;
    private readonly EnergyWeaponSystem _system;
    private readonly SharedAudioSystem _audio;
    private readonly HeatBar _bar = new() { MinSize = new Vector2(0, 8), HorizontalExpand = true, VerticalAlignment = VAlignment.Center };
    private bool _locked;

    /// <summary>This is what hides, not the whole control: a hidden control never updates, so it would stay hidden.</summary>
    public readonly BoxContainer Row = new() { SeparationOverride = 4, HorizontalExpand = true, Margin = new Thickness(4, 0) };
    public readonly Label Text = new() { StyleClasses = { StyleNano.StyleClassItemStatus } };

    public EnergyHeatStatus(Entity<EnergyWeaponComponent> gun, EnergyWeaponSystem system, SharedAudioSystem audio)
    {
        (_gun, _system, _audio) = (gun, system, audio);
        HorizontalExpand = true;
        Row.AddChild(Text);
        Row.AddChild(_bar);
        AddChild(Row);
        Refresh();
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        Refresh();
    }

    private void Refresh()
    {
        var gun = _gun.Comp;
        Row.Visible = !gun.Deleted && _system.HasParts(gun);
        if (!Row.Visible)
            return;

        var heat = _system.Heat(gun);
        var wait = _system.SecondsUntilReady(gun);
        var locked = wait > 0f;
        if (_locked && !locked)
            _audio.PlayGlobal(ReadySound, Filter.Local(), false);
        _locked = locked;

        var colour = locked && gun.Lock == EnergyLock.Overheated || heat >= SharedEnergyWeaponSystem.HotWarning ? Hot : heat >= 50f ? Warm : Cool;
        // Blinks while you have to wait.
        if (locked && wait % 0.4f > 0.2f)
            colour = Color.White;
        Text.Text = locked
            ? Loc.GetString(gun.Lock == EnergyLock.Overheated ? "energy-weapon-status-overheated" : "energy-weapon-status-cooling", ("seconds", wait.ToString("0.0")))
            : Loc.GetString(heat >= SharedEnergyWeaponSystem.HotWarning ? "energy-weapon-status-hot" : "energy-weapon-status-heat");
        Text.FontColorOverride = colour;
        (_bar.Heat, _bar.Colour) = (heat / 100f, colour);
    }

    private sealed class HeatBar : Control
    {
        public float Heat;
        public Color Colour;

        protected override void Draw(DrawingHandleScreen handle)
        {
            var box = PixelSizeBox;
            handle.DrawRect(box, Color.Black);
            var inside = new UIBox2(box.Left + 1, box.Top + 1, box.Right - 1, box.Bottom - 1);
            handle.DrawRect(inside, Color.FromHex("#3a3f3d"));
            handle.DrawRect(new UIBox2(inside.Left, inside.Top, inside.Left + inside.Width * Math.Clamp(Heat, 0f, 1f), inside.Bottom), Colour);
        }
    }
}
