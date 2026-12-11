# #Reclamation Project - augments

trait-name-ReclamationCyberneticist = Cyberneticist
trait-description-ReclamationCyberneticist = You know how to build augments. At a tinker, armor or weapon workbench you can make normal-grade augments in implanters. Without this trait the benches show the recipes but you can't make them.
cyber-lathe-denied = You don't know how to build this. You need the Cyberneticist trait.

lathe-category-rpaugtinker = Augments
lathe-category-rpaugarmor = Augments (body)
lathe-category-rpaugweapon = Augments (weapons)
lathe-category-rpauginstitute = Augments

cyber-fit-slot-full = There's no room left for that augment.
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

cyber-dermal-block = The dermal shield flares and stops the hit!
cyber-heart-restart = Your cyber heart jolts you back to life!
cyber-overclock-no-link = It needs a brain link to work.
cyber-overclock-cooldown = The overclock isn't ready yet.
cyber-overclock-on = Everything slows down around you.
cyber-iatric-inject = Your iatric monitor injects a vial.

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
cyber-chamber-removed = The augment chamber takes out the {$name}. It's back in its implanter, in the chamber.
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

cyber-backdoor-verb = Cut out augment backdoor
cyber-backdoor-need-tool = You need a multitool in hand.
cyber-backdoor-too-dumb = You can't make sense of this wiring. (Needs Intelligence 8.)
cyber-backdoor-done = You find a hidden link in the {$augment} and cut it out.
cyber-backdoor-broke = You cut the hidden link, but the {$augment} dies with it.
cyber-iatric-loaded = You load the {$item} into your iatric monitor.
cyber-iatric-cant-load = That doesn't fit, or both vial slots are full.
cyber-iatric-empty = Your iatric monitor has no vials.

trait-name-ReclamationKeepAugments = Keep augments between rounds
trait-description-ReclamationKeepAugments = Your augments are saved at the end of the round and put back in next round. Only works if an admin has put you on the augment whitelist. Leave this off to start every round clean.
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
cyber-saved-not-whitelisted = You're not on the augment whitelist, so augments aren't kept between rounds.
cyber-saved-expander = Body Expander doses: {$doses}
cyber-saved-broken = (broken)
cyber-saved-off = (shut off)
cyber-saved-remove = Remove
cyber-surgery-removed = You take an augment out.
cyber-surgery-removed-broken = You take out a broken augment. It's useless now.


# #Reclamation Project - fitting a bare augment by hand
cyber-hand-fit-start = You start fitting {THE($augment)} into {THE($target)}...
cyber-hand-fit-done = You fit {THE($augment)} into {THE($target)}.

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
