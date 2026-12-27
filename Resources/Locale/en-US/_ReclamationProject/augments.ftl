# #Reclamation Project - augments

trait-name-ReclamationCyberneticist = Cyberneticist
trait-description-ReclamationCyberneticist = You know how to build augments. At a tinker, armor or weapon workbench you can make normal-grade augments in implanters. Without this trait the benches show the recipes but you can't make them. You can also take out any augment, advanced ones too, without hurting anyone.
cyber-lathe-denied = You don't know how to build this. You need the Cyberneticist trait.

lathe-category-rpaugtinker = Augments
lathe-category-rpaugarmor = Augments (body)
lathe-category-rpaugweapon = Augments (weapons)
lathe-category-rpauginstitute = Augments

cyber-fit-slot-full = There's no room left for that augment.
cyber-fit-autodoc = That can't be fitted by hand. Only the Institute augment chamber (the auto-doc) can do it.
cyber-fit-director-only = That augment only works in a Director.
cyber-fit-unique = You already have one of those.
cyber-fit-species = This body can't take augments.

cyber-overload-start = Too many augments! Your body is fighting them.
cyber-overload-twitch = Your augments spasm painfully.
cyber-overload-knockout = Your {$augment} cuts out!

cyber-infection-start = The augment site feels hot and swollen.
cyber-infection-tick = The augment site throbs. It's infected.
cyber-infection-end = The infection at the augment site has cleared.

cyber-popout-deploy = The {$item} snaps out of your arm.
cyber-popout-no-hand = You need a free hand.
cyber-popout-switched = Tool set: {$item}.

cyber-dermal-on = Dermal shields on.
cyber-dermal-off = Dermal shields off.
cyber-speed-legs-on = Speed legs on.
cyber-speed-legs-off = Speed legs off. You run at normal speed.
cyber-scan-blocker-on = Scan blocker on. Nobody else can scan your augments.
cyber-scan-blocker-off = Scan blocker off. Scans can see your augments.
cyber-arm-look-title-laser = Arm laser look
cyber-arm-look-title-rifle = Arm rifle look
cyber-arm-look-metal = Metal colour
cyber-arm-look-light = Light colour
cyber-arm-look-own-colours = Normal colours
cyber-arm-look-save = Save
cyber-arm-look-saved = Saved. Your arm gun will look like this every round.
cyber-arm-look-changed = Changed.
cyber-arm-look-brasscuff = Brass cuff
cyber-arm-look-pipboy = Pip-Boy
cyber-arm-look-leatherstraps = Leather straps
cyber-arm-look-openarm = Open arm
cyber-arm-look-lightring = Light ring
cyber-arm-look-rustypipe = Rusty pipe
cyber-arm-look-institutewhite = Institute white
cyber-arm-look-blackband = Black band
cyber-dermal-status = {$left}/{$max} hits left.
cyber-dermal-refill-in = Next one in {$seconds} {$seconds ->
    [one] second
   *[other] seconds
}.
cyber-dermal-empty = Dermal shields empty! One hit comes back every {$seconds} seconds.
alerts-rp-dermal-shield-name = Dermal shields
alerts-rp-dermal-shield-desc = The number is how many more hits they can block. They come back one at a time. The timer shows when the next one is ready.
cyber-heart-restart = Your cyber heart jolts you back to life!
cyber-heart-choice = Your cyber heart is still charged. Press Restart Heart on your hotbar if you choose to come back.
cyber-heart-cooldown = Your cyber heart is still recharging. It can restart you again in { $minutes } min.
cyber-heart-dead = Your cyber heart doesn't answer.
cyber-overclock-no-link = It needs a brain link to work.
cyber-overclock-cooldown = The overclock isn't ready yet.
cyber-overclock-on = Everything slows down around you.
cyber-iatric-inject = Your iatric monitor injects you.

cyber-expander-max = That body can't take any more doses.
cyber-expander-done = You feel room open up inside you.

cyber-laser-power-low = Low
cyber-laser-power-normal = Normal
cyber-laser-power-high = High
cyber-laser-power-overcharge = Overcharge
cyber-laser-power-set = Power set to {$power}.
cyber-laser-examine = Power: [color=yellow]{$power}[/color].
cyber-laser-fusion-warning = [color=orange]Fusion core: you take a little radiation every shot.[/color]
cyber-laser-self-charge = No cell: built-in charge has [color=cyan]{$shots}/{$max}[/color] weak shots. It slowly recharges.

cyber-chamber-verb-open = Open augment chamber
cyber-chamber-window-title = Institute augment chamber
cyber-chamber-window-contents = In the chamber
cyber-chamber-window-install = Install
cyber-chamber-window-install-all = Install all
cyber-chamber-window-working = Working... keep still.
cyber-chamber-window-no-patient = Strap a patient into the chamber to see their augments.
cyber-chamber-no-access = Access denied.
cyber-chamber-no-patient = Strap a patient in first.
cyber-chamber-empty = Put an augment in the chamber first.
cyber-chamber-start = The augment chamber hums and starts working.
cyber-chamber-done = The augment chamber finishes. Installed: {$count}.
cyber-chamber-window-installed = Fitted in the patient
cyber-chamber-window-remove = Remove
cyber-chamber-start-remove = The augment chamber hums and starts taking an augment out.
cyber-chamber-removed = The augment chamber takes out the {$name}. It's in the chamber.
cyber-chamber-removed-broken = The augment chamber takes out the {$name}. It was broken, so it's scrapped.
cyber-chamber-window-no-augments = No augments fitted.

cyber-control-title = Implant Control
cyber-control-search = Search names...
cyber-control-refresh = Refresh
cyber-control-count = {$people} people · {$implants} implants
cyber-control-log-title = Log
cyber-control-all-off = Shut off all
cyber-control-all-on = Turn all on
cyber-control-shut-off = Shut off
cyber-control-turn-on = Turn on
cyber-control-status-on = ON
cyber-control-status-off = SHUT OFF
cyber-control-status-lost = SIGNAL LOST
cyber-control-status-broken = BROKEN
cyber-control-jolt = A sharp jolt runs through you. Your {$augment} goes dead!
cyber-control-back-on = Your {$augment} hums back to life.
cyber-control-log-off = {$augment} in {$person}: shut off.
cyber-control-log-on = {$augment} in {$person}: turned on.

cyber-backdoor-verb = Cut out hidden transmitter
cyber-backdoor-need-tool = You need a multitool in hand.
cyber-backdoor-spotted = [color=yellow]Looking closely, you spot a tiny hidden transmitter wired into it. You could cut it out with a multitool.[/color]
cyber-backdoor-too-dumb = You can't make sense of this wiring. (Needs Intelligence 10.)
cyber-backdoor-done = You find a hidden link in the {$augment} and cut it out.
cyber-backdoor-broke = You cut the hidden link, but the {$augment} dies with it.
cyber-iatric-loaded = You load the {$item} into your iatric monitor.
cyber-iatric-cant-load = That doesn't fit, or your iatric monitor is full.
cyber-iatric-empty = Your iatric monitor is empty.
cyber-iatric-items = {$count ->
    [one] 1 vial or injector
   *[other] {$count} vials or injectors
}

trait-name-ReclamationKeepAugments = Keep augments between rounds
trait-description-ReclamationKeepAugments = Keep your augments between rounds for 10 perk points. Players on the augment whitelist keep them automatically and can select this perk for free.
cyber-persist-on = Your augments will be saved for this character and put back next round.
cyber-injector-hand-inject = You inject {THE($target)} with {$amount}u.
cyber-injector-hand-injected = You feel a sharp prick!
cyber-injector-hand-empty = No filled darts in your injector hand.
cyber-dodge = Dodged!
cyber-weak-spot = Weak spot!
cyber-brainlink-emp = Your brain link fizzes and goes dead!
cyber-loading-title = Loading Panel
cyber-loading-held = In your hand: {$item}
cyber-loading-held-none = In your hand: nothing. Hold a dart, vial, round or cell.
cyber-loading-none = No augments that take ammo.
cyber-loading-ammo = Loaded: {$ammo}
cyber-loading-load = Load
cyber-loading-eject = Take out
cyber-loading-empty = empty
cyber-loading-hold-something = Hold the dart, vial, round or cell you want to load.
cyber-loading-doesnt-fit = {CAPITALIZE(THE($item))} doesn't fit there.
cyber-stim-tank-empty = Your stim tank is empty.
cyber-stim-tank-injected = The stim pump injects {$amount}u.
cyber-stim-tank-filled = You fill the stim tank with {$amount}u.
cyber-stim-tank-label = Tank

# #Reclamation Project - character editor: saved augments
cyber-saved-button = Saved augments
cyber-saved-button-tooltip = See the augments saved on this character and remove any you don't want next round.
cyber-saved-title = Saved augments: {$name}
cyber-saved-loading = Loading...
cyber-saved-none = No augments saved on this character.
cyber-saved-not-whitelisted = You need the Keep augments between rounds perk to retain augments without the augment whitelist.
cyber-saved-expander = Body Expander doses: {$doses}
cyber-saved-broken = (broken)
cyber-saved-off = (shut off)
cyber-saved-remove = Remove
cyber-remove-no-trait = This augment is beyond you. (Taking out advanced augments needs the Cyberneticist trait.)
cyber-remove-pain = It feels like your nerves are being torn out!
cyber-remove-pain-dulled = You feel wires tearing loose, but the painkillers dull it.
cyber-remove-shocked = You touch a live wire and it shocks you!
cyber-surgery-removed = You take an augment out.
cyber-surgery-removed-broken = You take out a broken augment. It's useless now.
cyber-surgery-examine-augments = [color=lightblue]Through the open incision you can see {$count ->
    [one] an augment
   *[other] {$count} augments
} wired in.[/color]


# #Reclamation Project - the craftable augment table (same window as the chamber, its own words)
cyber-chamber-verb-install = Install augments
cyber-table-verb-open = Open augment table
cyber-table-window-title = Augment table
cyber-table-window-contents = On the table's tray
cyber-table-window-no-patient = Lay a patient on the table to see their augments.
cyber-table-no-patient = Lay a patient on the table first.
cyber-table-no-trait = You don't know how to fit augments. (Needs the Cyberneticist trait.)
cyber-table-not-yourself = You can't operate on yourself. Someone else has to work the table.
cyber-table-no-advanced = This table can't handle that augment. It's Advanced: only the Institute chamber can.
cyber-table-start = You start working on the patient.
cyber-table-done = You finish. Installed: {$count}.
cyber-table-start-remove = You start taking an augment out.
cyber-table-removed = You take out the {$name}. It's on the tray.
cyber-table-removed-broken = You take out the {$name}. It was broken, so it's scrapped.

# #Reclamation Project - pop-out arm item messages
cyber-popout-chainsaw-deploy = Your arm unfolds and a chainsaw whirs out.
cyber-popout-chainsaw-retract = The chainsaw folds back into your arm.
cyber-popout-shield-deploy = Plates fan out of your forearm and lock into a shield.
cyber-popout-shield-retract = The shield plates fold back into your arm.
cyber-popout-tool-surgery-deploy = Your hand folds back and a set of surgical tools clicks out.
cyber-popout-tool-surgery-retract = The surgical tools fold back into your arm.
cyber-popout-tool-engineering-deploy = Your hand folds back and a set of engineering tools clicks out.
cyber-popout-tool-engineering-retract = The engineering tools fold back into your arm.
cyber-popout-tool-farming-deploy = Your hand folds back and a spade clicks out.
cyber-popout-tool-farming-retract = The spade folds back into your arm.
cyber-popout-tool-scavenging-deploy = Your hand folds back and a shovel clicks out.
cyber-popout-tool-scavenging-retract = The shovel folds back into your arm.
cyber-popout-laser-deploy = Your arm unfolds and a laser emitter hums out.
cyber-popout-laser-retract = The laser emitter folds back into your arm.
cyber-popout-rifle-deploy = Your arm unfolds and a rifle pops out.
cyber-popout-rifle-retract = The rifle folds back into your arm.
cyber-popout-injector-deploy = Your fingers part and an injector slides out.
cyber-popout-injector-retract = The injector slides back into your hand.

# #Reclamation Project - arm rifle inventory
cyber-loading-open = Open
cyber-arm-rifle-rounds = {$count} rounds
cyber-injector-hand-darts = {$count} darts

# #Reclamation Project - hostages (10 Strength or a Muscle Booster)
hostage-verb-take = Take hostage
hostage-verb-take-not-awake = They have to be conscious.
hostage-verb-release = Let go of hostage
hostage-verb-break-arm = Break their arm
hostage-verb-break-leg = Break their leg
hostage-limb-head = head
hostage-limb-chest = body
hostage-limb-left-arm = left arm
hostage-limb-right-arm = right arm
hostage-limb-left-leg = left leg
hostage-limb-right-leg = right leg
hostage-taken-holder = You take {THE($target)} hostage by the {$limb}.
hostage-taken-target = {CAPITALIZE(THE($holder))} takes you hostage by the {$limb}! Try to move to struggle free.
hostage-taken-others = {CAPITALIZE(THE($holder))} takes {THE($target)} hostage!
hostage-released = You let go of your hostage.
hostage-hold-broken = The hostage hold is broken.
hostage-struggle-start = You struggle against the hold...
hostage-struggle-holder = {CAPITALIZE(THE($target))} is struggling to break free!
hostage-escaped = You break free!
hostage-escaped-holder = {CAPITALIZE(THE($target))} breaks free of your hold!
hostage-break-start = {CAPITALIZE(THE($holder))} starts bending your limb the wrong way!
hostage-break-done = You snap {THE($target)}'s {$limb}.
hostage-break-victim = Your {$limb} snaps!
# #Reclamation Project - Director's Muscles
hostage-verb-knock-out = Knock them out
hostage-verb-knock-down = Throw them down
hostage-knock-out-start = {CAPITALIZE(THE($holder))} squeezes your throat!
hostage-knock-out-done = {CAPITALIZE(THE($target))} goes limp in your grip.
hostage-knock-out-victim = Everything goes black...
hostage-knock-down-start = {CAPITALIZE(THE($holder))} lifts you off your feet!
hostage-knock-down-done = You throw {THE($target)} to the ground.
hostage-knock-down-victim = {CAPITALIZE(THE($holder))} throws you to the ground!
hostage-knock-fail = It doesn't work on {THE($target)}.

# #Reclamation Project - Advanced augments are trackers: how they show on the Institute's map
wasteland-map-augment-signal = {$name} (augment signal)
wasteland-map-dead-signal = {$name} (dead)
cyber-piston-fists-resetting = Your pistons are still recharging ({ $seconds }s). That punch only knocked them back.
