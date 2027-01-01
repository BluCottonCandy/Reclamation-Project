# #Reclamation Project - relay step, threat sense, command voice, mind read and shock skin (user, 2026-12-25)
relay-step-held = You can't relay like this.
relay-step-too-far = That's too far.
relay-step-blocked = You can't relay there.

threat-sense-buzz = Someone is aiming at you!

command-voice-nobody = There are no synths near you.
command-voice-user = { $count ->
    [one] A synth follows your command.
   *[other] { $count } synths follow your command.
}
command-voice-synth = You follow the command. You're faster and tougher!

mind-read-verb = Read mind
mind-read-start = You put your hand on {THE($target)}'s head...
mind-read-name = Their name is { $name }.
mind-read-all = Their name is { $name }. Job: { $job }. Faction: { $faction }.
mind-read-no-job = none
mind-read-no-faction = none

shock-skin-shocked = {CAPITALIZE(THE($target))} shocks you!
shock-skin-user = You shock {THE($target)}!

close-combat-sweep-button = Leg sweep
close-combat-disarm-start-user = You pull at {THE($target)}'s {$weapon}...
close-combat-disarm-start-target = {CAPITALIZE(THE($user))} is pulling at your {$weapon}!
