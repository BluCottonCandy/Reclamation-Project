# #Reclamation Project - Pip-Boy bio-monitor

bio-monitor-no-access = You need a Pip-Boy, a med scanner in hand, INT 10, or the Field Medic perk to read your body like that.

trait-name-ReclamationFieldMedic = Field Medic
trait-description-ReclamationFieldMedic = You've patched yourself up enough times to know your own body. Open your bio-monitor without a Pip-Boy, and dig out bullets and shrapnel with your hands as well as with tools (deep rifle rounds still need a hemostat). Right-click a nearby patient and choose Assess Health to check their injuries without a scanner. You can also do surgery on yourself (lie down first). Same as having INT 10. Gen 3 synths and Coursers already have this.
bio-monitor-self-surgery-hint = You can't operate on yourself without the Field Medic perk. To dig out your own bullets, hold a hemostat, open your bio-monitor and press Remove.
bio-monitor-self-surgery-perk = You can't operate on yourself. That takes the Field Medic perk (or INT 10).
bio-monitor-too-far = You're too far away.
bio-monitor-need-hand = You need a free hand.
bio-monitor-needs-tool = The {$item} is in too deep. You need a hemostat.
bio-monitor-removing-other = {CAPITALIZE(THE($user))} is digging the {$item} out of you!
bio-monitor-removed = You pull out the {$item}.
bio-monitor-removed-bleeding = You yank out the {$item}. It starts bleeding.

bio-monitor-window-title = Vault-Tec bio-monitor
bio-monitor-window-title-institute = Institute BioScience diagnostic
bio-monitor-source-institute = BioScience Division - subject scan
bio-monitor-source-pipboy = Pip-Boy
bio-monitor-source-intelligence = Self check
bio-monitor-assess-health = Assess Health
bio-monitor-source-assessment = Field assessment
bio-monitor-source-scanner = Med scanner
bio-monitor-patient = Patient: {$name}
bio-monitor-body-header = Body - click a limb
bio-monitor-organ-injuries = Organ injuries
bio-monitor-legend = [color=#97C459]■[/color] ok   [color=#EF9F27]■[/color] hurt   [color=#E24B4A]■[/color] critical   [color=#EF9F27]●[/color] stuck item
bio-monitor-legend-institute = [color=#3E95BE]■[/color] nominal   [color=#B8650F]■[/color] damaged   [color=#B3302E]■[/color] critical   [color=#B8650F]●[/color] foreign object
bio-monitor-synthetic = Synthetic tissue: foreign objects cause minimal harm. Nanites cannot expel them.
bio-monitor-limb-missing = Missing
bio-monitor-integrity = Integrity
bio-monitor-no-damage = No damage
bio-monitor-fracture = Fracture - {$healed}% healed
bio-monitor-fracture-splinted = Fracture (splinted) - {$healed}% healed
bio-monitor-fracture-time = Heals on its own in about {$minutes} min.
bio-monitor-fracture-help = Faster asleep on a medical bed, or set it with surgery to fix it now. A splint helps you walk.
bio-monitor-embedded-header = Embedded objects
bio-monitor-embedded-count = {$count ->
    [one] 1 item
   *[other] {$count} items
}
bio-monitor-embedded-none = Nothing stuck in this limb.
bio-monitor-embedded-time = {$how} - {$seconds}s each
bio-monitor-bleed-risk-none = No bleed risk
bio-monitor-bleed-risk = {$percent}% chance it starts bleeding
bio-monitor-bleed-risk-heavy = {$percent}% chance of heavy bleeding (unskilled)
bio-monitor-how-tool = Tool
bio-monitor-how-skilled = Skilled hands
bio-monitor-how-hands = Bare hands (slow)
bio-monitor-how-needs-tool = Deep - needs a hemostat
bio-monitor-remove = Remove
bio-monitor-removing = Removing...
bio-monitor-tooltip-click-remove = Click to pull it out ({$seconds}s)
bio-monitor-tooltip-click-limb = Click to see this limb
bio-monitor-vitals-header = Vitals
bio-monitor-overall = Overall
bio-monitor-damage-total = Damage
bio-monitor-blood = Blood
bio-monitor-bleeding = bleeding
bio-monitor-rads = Rads
bio-monitor-rad-stage-none = clean
bio-monitor-rad-stage-minor = minor sickness
bio-monitor-rad-stage-advanced = advanced sickness
bio-monitor-rad-stage-critical = critical sickness
bio-monitor-rad-stage-deadly = deadly dose
bio-monitor-rad-exposure = Geiger: {$rate} rad/s right now
bio-monitor-rad-x = Rad-X active
bio-monitor-radaway = RadAway flushing rads
bio-monitor-pulse-header = Pulse
bio-monitor-bpm = bpm
bio-monitor-condition-header = Condition
bio-monitor-temp = Temp
bio-monitor-hunger = Hunger
bio-monitor-thirst = Thirst
bio-monitor-breathing = Breathing
bio-monitor-breathing-ok = OK
bio-monitor-breathing-bad = Suffocating
bio-monitor-internal-bleeding = Internal bleeding
bio-monitor-internal-bleeding-help = Won't stop on its own. Fix: "Repair internal bleeding" surgery on the chest (open incision, then hemostat). Blood packs slow it.
bio-monitor-low-blood = Low blood
bio-monitor-low-blood-help = Keeps hurting until blood is back above 90%. Fix: blood packs or saline.
bio-monitor-chems-header = In bloodstream
bio-monitor-poisoned = Poisoned
bio-monitor-chem-poison = POISON
bio-monitor-chem-drug = drug
bio-monitor-chem-medicine = med
bio-monitor-chem-other = other
bio-monitor-in-blood-none = Nothing
bio-monitor-status-dead = DECEASED
bio-monitor-status-crit = CRITICAL

bio-monitor-hunger-overfed = Stuffed
bio-monitor-hunger-okay = Fed
bio-monitor-hunger-peckish = Peckish
bio-monitor-hunger-starving = Starving
bio-monitor-hunger-dead = Starved
bio-monitor-thirst-overhydrated = Full
bio-monitor-thirst-okay = Fine
bio-monitor-thirst-thirsty = Thirsty
bio-monitor-thirst-parched = Parched
bio-monitor-thirst-dead = Dehydrated

body-part-name-head = Head
body-part-name-torso = Chest
body-part-name-groin = Groin
body-part-name-leftarm = Left arm
body-part-name-lefthand = Left hand
body-part-name-rightarm = Right arm
body-part-name-righthand = Right hand
body-part-name-leftleg = Left leg
body-part-name-leftfoot = Left foot
body-part-name-rightleg = Right leg
body-part-name-rightfoot = Right foot
