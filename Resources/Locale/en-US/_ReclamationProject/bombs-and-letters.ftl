# Timer
bomb-timer-verb = Set timer
bomb-timer-title = Bomb timer
bomb-timer-minutes = minutes
bomb-timer-seconds = seconds
bomb-timer-silent = Silent (never beeps)
bomb-timer-save = Set time
bomb-timer-start = Start countdown
bomb-timer-error = Pick a time from { $min } to { $max } minutes.
bomb-timer-set = Timer set to { $minutes } min { $seconds } s.
bomb-timer-set-silent = Timer set to { $minutes } min { $seconds } s, silent.
timer-verb-silent = Make the timer silent
timer-verb-beep = Make the timer beep
timer-popup-silent = The timer won't beep.
timer-popup-beep = The timer will beep.

# Gift box
bomb-gift-verb = Put in the gift box
bomb-parcel-verb = Put in a plain parcel
bomb-gift-not-institute = You don't know how to pack this safely. Only the Institute does.
bomb-gift-not-yours = It's ticking and bolted down. You can't box it up.
big-gift-opening = You start opening it...

# Letters
letter-verb-seal = Seal
letter-verb-tear = Tear open
letter-verb-fold = Fold into an envelope
letter-sealed = You seal it.
letter-examine-open = It isn't sealed.
letter-examine-sealed = It's [color=yellow]sealed[/color].
letter-examine-torn = It has been [color=red]torn open[/color].
letter-examine-bulky = It isn't flat. There's [color=orange]something thick[/color] inside.
letter-examine-text = It says: "{ $text }"
letter-write-title = Write on it
letter-write-prompt = To, from or a short line (up to { $max } letters)

# Flare gun
flare-loader-used = That flare is already used.
flare-loader-full = It's already loaded.
flare-loader-closed = Open the flare gun first.

# Defusing
bomb-defuse-title = Bomb
bomb-defuse-bolts = Hold the mouse on a bolt until it comes out (you need a screwdriver in your hand). All the bolts have to go.
bomb-defuse-bolts-left = { $bolts ->
    [one] 1 bolt left.
   *[other] { $bolts } bolts left.
}
bomb-defuse-panel-warning = DO NOT OPEN
bomb-defuse-need-screwdriver = You need a screwdriver in your hand.
bomb-defuse-fake = Bomb defused.
bomb-defuse-fake-screen-1 = BOMB
bomb-defuse-fake-screen-2 = DEFUSED
bomb-defuse-fake-kidding = Just kidding.
bomb-defuse-fake-kidding-1 = JUST
bomb-defuse-fake-kidding-2 = KIDDING
bomb-defuse-fake-over = Failsafe activated.
bomb-defuse-fake-trick = The bomb is still live!
bomb-defuse-step = Step { $step } of { $total }
bomb-defuse-mistakes = Mistakes { $count } of 3 (all the steps together)
bomb-defuse-wires = Cut the wire that goes to: { $part }. { $cuts } to cut. After every cut the wires move. You can slide the steel plate out of the way.
bomb-defuse-wires-next = Correct. The wires are moving! Next, cut the one that goes to: { $part }.
bomb-defuse-wires-wrong = Wrong wire! That one went to: { $part }.
bomb-defuse-wires-mixed = The wires have moved. Now cut the one that goes to: { $part }.
bomb-defuse-need-cutter = You need wirecutters in your hand.
bomb-defuse-need-tester = You need a multitool in your hand.
bomb-defuse-tester = Test a wire (multitool, costs 5 seconds)
bomb-defuse-tester-on = Click a wire to see where it goes.
bomb-defuse-tested = That one goes to: { $part }.
bomb-defuse-code = Find the 4 digit code: numbers 1 to 6, all different. You have { $tries } tries. Green: right digit, right spot. Yellow: right digit, wrong spot.
bomb-defuse-code-left = { $tries ->
    [one] 1 try left.
   *[other] { $tries } tries left.
}
bomb-defuse-code-out = Out of tries! Every wrong code from here is a mistake.
bomb-defuse-code-delete = Delete
bomb-defuse-code-enter = Enter
bomb-defuse-loose = Take the bomb apart and get the igniter out. Cut a part's wire first, then drag the part out. Read the manual: the wrong wire or the wrong order is a mistake.
bomb-defuse-loose-cut = Wire cut.
bomb-defuse-loose-stuck = The { $part } is stuck: something is clamped over it.
bomb-defuse-loose-left = { $parts ->
    [0] Only the igniter is left. Check the switches first.
    [one] Out it comes. 1 part left.
   *[other] Out it comes. { $parts } parts left.
}
bomb-defuse-loose-battery-out = The battery is out: every wire is dead now.
bomb-defuse-loose-live = That { $color } wire was live!
bomb-defuse-loose-wired = The { $part } still had its wire on!
bomb-defuse-loose-order = Wrong order! The { $part } had to come out first.
bomb-defuse-loose-early = The igniter comes out last!
bomb-defuse-loose-switches = The switches were wrong!
bomb-defuse-loose-mixed = Everything in it has changed, and so has the manual.
bomb-defuse-loose-wire = { $color } wire
bomb-defuse-loose-igniter = igniter
bomb-defuse-loose-battery = battery
bomb-defuse-loose-timer = timer
bomb-defuse-loose-board = chip board
bomb-defuse-loose-clockwork = clockwork
bomb-defuse-loose-radio = radio
bomb-defuse-loose-plugboard = plug board
bomb-defuse-loose-coil = coil
bomb-defuse-color-red = red
bomb-defuse-color-yellow = yellow
bomb-defuse-color-green = green
bomb-defuse-color-blue = blue
bomb-manual-title = Bomb manual
bomb-manual-wires = 1. Wires
bomb-manual-wires-lamp = Lamp { $one } or { $two }: { $wire } wires are safe.
bomb-manual-wires-other = Any other lamp: { $wire } wires are safe.
bomb-manual-wires-live = The others are live until the battery is out.
bomb-manual-order = 2. Order
bomb-manual-order-even = Serial ends even: { $first } before { $then }.
bomb-manual-order-odd = Serial ends odd: { $first } before { $then }.
bomb-manual-order-radio = With a radio: { $first } before { $then }.
bomb-manual-order-no-radio = No radio: { $first } before { $then }.
bomb-manual-switches = 3. Switches, then igniter
bomb-manual-switch-radio = 1 up if the bomb has a radio.
bomb-manual-switch-letter = 2 up if the serial has { $one } or { $two }.
bomb-manual-switch-same = 3 up if 1 and 2 are the same.
bomb-manual-switch-different = 3 up if 1 and 2 are different.
bomb-manual-lamp = Lamp
bomb-manual-serial = Serial
bomb-manual-switch = Switches
bomb-defuse-core = Drag the core up out of its housing. Let go to cut its wires, in the order on the screen. It swings and sinks while you cut: pull it back up before it drops.
bomb-defuse-core-next = Good cut. Keep the core up.
bomb-defuse-core-wrong = Wrong wire!
bomb-defuse-core-dropped = The core dropped back into its housing!
bomb-defuse-core-mixed = Its wires have moved and the order has changed. Look at the screen again.
bomb-defuse-core-screen = CUT IN THIS ORDER
bomb-defuse-core-low = LIFT THE CORE
bomb-defuse-core-reach = WIRES IN REACH
bomb-defuse-core-red = red
bomb-defuse-core-black = black
bomb-defuse-core-yellow = yellow
bomb-defuse-core-white = white
bomb-defuse-core-green = green
bomb-defuse-failsafe = FAILSAFE ACTIVATED
bomb-defuse-penalty = You lost a third of the time and the clock runs faster.
bomb-defuse-part-clock = clock
bomb-defuse-part-battery = battery
bomb-defuse-part-lamp = lamp
bomb-defuse-part-antenna = antenna
bomb-defuse-part-motor = motor
bomb-defuse-part-fuse = fuse
bomb-defuse-part-sensor = sensor
bomb-defuse-part-spare = spare

# Fission charge
fission-charge-farewell = Have a nice day.
fission-charge-slot = Payload canister
fission-charge-drill = The charge drives its legs into the floor!
fission-charge-drilled = Its legs are in the floor. It isn't going anywhere.
fission-charge-examine-drilled = It is [color=red]drilled into the floor[/color].
fission-charge-tamper-live = The countdown stops, but something inside still hums. Don't move it!
fission-charge-tamper-warning = Its anti-tamper is still live. Moving it will set it off!
fission-charge-examine-tamper = Defused, but its [color=red]anti-tamper is still live[/color]. Moving it sets off a smaller blast.
fission-charge-examine-pull = [color=red]Pulling the payload out now sets it off.[/color]
fission-charge-payload-blast = Loaded with nothing but its own core: a huge blast.
fission-charge-payload-fire = Fitted with an [color=orange]incendiary payload[/color]: the full blast, and everything burns.
fission-charge-payload-gas = Fitted with a [color=cyan]dispersal payload[/color]: no blast, one huge cloud of whatever is in the canister.
fission-charge-payload-radiation = Fitted with a [color=#7CFF4F]fallout payload[/color]: the full blast, and the ground stays hot.
bomb-timer-tiles = tiles across
bomb-timer-tiles-error = Pick a size from { $min } to { $max } tiles.
bomb-timer-tiles-note = Blast: [color=orange]{ $tiles } tiles across[/color], about { $rooms } rooms.
fission-charge-size-set = Yield set: { $tiles } tiles across.
fission-charge-examine-size = Blast: [color=orange]{ $tiles } tiles across[/color].
