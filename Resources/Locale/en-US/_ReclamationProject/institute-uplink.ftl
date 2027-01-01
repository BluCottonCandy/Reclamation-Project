# #Reclamation Project - Institute uplink implant

institute-agent-name = Institute agent
institute-agent-objective = Serve the Institute. Follow the orders of the Director and your Division Head.
institute-uplink-unknown = Unknown

store-currency-display-research-point = Research Points
store-preset-name-institute-uplink = Institute uplink

store-category-institute-network = Network
store-category-institute-weapons = Weapons
store-category-institute-armor = Armor & MOD suits
store-category-institute-infiltration = Infiltration
store-category-institute-implants = Implants
store-category-institute-supplies = Field supplies
store-category-institute-command = Command
store-category-institute-reinforcements = Reinforcements

institute-listing-network-name = Open the Institute network
institute-listing-network-desc = Free. Send Research Points to other members. The Director and Division Heads also manage PINs and objectives here.

institute-uplink-chat-wrap = [color=#4fd2e0][bold]Institute:[/bold] {$message}[/color]
institute-uplink-welcome = You are an Institute agent. Your uplink implant is the button in your action bar. Your PIN is in your character menu (C).
institute-uplink-briefing = You are an Institute agent. The Director and your Division Head give you objectives; finishing them earns Research Points for your uplink.
institute-uplink-briefing-pin = Your uplink PIN: {$pin} (it also unlocks your Institute tablet)

institute-uplink-pin-title = Institute uplink
institute-uplink-pin-prompt = Enter your 4-digit PIN. It is in your character menu (C).
institute-uplink-pin-submit = Unlock
institute-uplink-pin-wrong = Wrong PIN. The Director has been told.
institute-uplink-pin-alert = Wrong uplink PIN entered by {$name}.
institute-tablet-pin-alert = Wrong tablet PIN entered by {$name}.
institute-tablet-pin-title = Institute tablet
institute-tablet-pin-prompt = This tablet is locked. Enter its owner's 4-digit PIN.
institute-tablet-unlocked = Tablet unlocked. Use it again to open it.
institute-uplink-pin-reset = {$by} changed your uplink PIN. Check your character menu (C) for the new one.

institute-network-title = Institute network
institute-network-balance = Research Points: {$amount}
institute-network-refresh = Refresh
institute-network-send-heading = Send Research Points
institute-network-nobody = No other Institute members.
institute-network-nobody-managed = Nobody you can give orders to yet.
institute-network-amount = Amount
institute-network-send = Send
institute-network-not-enough = You don't have that many Research Points.
institute-network-points-sent = Sent {$amount} Research Points to {$name}.
institute-network-points-received = {$name} sent you {$amount} Research Points.

institute-network-members-heading = Members
institute-network-reset-all = Reset all PINs
institute-network-reset-pin = Random PIN
institute-network-set-pin = Set PIN
institute-network-pin-current = PIN {$pin}
institute-network-pin-invalid = A PIN is exactly 4 digits.
institute-network-pin-set = Changed {$name}'s PIN.
institute-network-pins-reset = Reset {$count ->
    [one] 1 PIN
   *[other] {$count} PINs
}.
institute-network-no-objectives = No objectives.
institute-network-objective-line = {$title} | {$reward} RP | {$status}
institute-network-status-open = open
institute-network-status-done = done
institute-network-status-paid = paid
institute-network-force = Force complete
institute-network-remove = Remove

institute-network-assign-heading = Give an objective
institute-network-assign-to = Member
institute-network-assign-kind = Type
institute-network-assign-person = Target
institute-network-assign-item = Item
institute-network-assign-title = Title
institute-network-assign-text = Details
institute-network-assign-title-hint = Short order, e.g. Recover the holodisk from Goodneighbor
institute-network-assign-text-hint = Optional details
institute-network-assign-reward = Reward (RP)
institute-network-assign-give = Give objective
institute-network-pick-person = Pick a target first.
institute-network-pick-item = Pick an item first.
institute-network-need-title = Custom orders need a title.
institute-network-objective-failed = That objective could not be given.
institute-network-objective-given = Objective given: {$title}
institute-network-objective-removed = Objective removed: {$title}
institute-network-objective-removed-member = Objective withdrawn: {$title}
institute-network-objective-forced = Marked as complete: {$title}
institute-network-new-orders = New orders from {$by}: {$title} ({$reward} Research Points)
institute-network-objective-paid = Objective complete: {$title}. +{$reward} Research Points.

institute-objective-kind-steal = Steal an item
institute-objective-kind-kill = Kill a person
institute-objective-kind-protect = Protect a person
institute-objective-kind-survive = Stay alive and undetected
institute-objective-kind-custom = Custom order

institute-objective-kill-title = Kill {$targetName}, {CAPITALIZE($job)}
institute-objective-protect-title = Keep {$targetName}, {CAPITALIZE($job)} alive
institute-objective-steal-title = Steal: {$item}
institute-objective-steal-desc = Get a {$item} and keep it on you.
institute-objective-custom-desc = Orders from the Institute. Your commander marks this complete.

institute-reinforcement-refunded = Nobody answered the relay signal. {$amount} Research Points refunded.
ghost-role-information-institute-reinforcement-rules = You are an Institute agent. Follow the orders of the Director and the Institute member who called you in. Normal antag rules apply.
ghost-role-information-institute-synth-name = Institute Gen 3 synth
ghost-role-information-institute-synth-description = Relay in to support Institute agents on the surface.
ghost-role-information-institute-courser-name = Institute Courser
ghost-role-information-institute-courser-description = Relay in as a Courser to hunt down the Institute's targets.

# Director's stock
store-category-institute-director-stock = Director's stock
institute-network-stock-heading = Director's stock (every uplink, saved between rounds)
institute-network-stock-empty = Nothing in the Director's stock yet.
institute-network-stock-line = {$item} - {$price} RP
institute-network-stock-search = Search items by name or ID
institute-network-stock-no-match = No items match.
institute-network-stock-price = Price (RP)
institute-network-stock-add = Add to shop
institute-network-stock-added = {$item} is now in every uplink for {$price} RP.
institute-network-stock-removed = {$item} was taken out of the uplink.
institute-network-stock-bad-price = The price has to be between {$min} and {$max} RP.
institute-network-stock-bad-item = That item can't be put in the uplink.

# Task board
institute-board-heading = Task board ({$held}/{$limit} taken)
institute-board-empty = No open tasks.
institute-board-line = {$title} | {$reward} RP | from {$by}
institute-board-accept = Accept
institute-board-post = Post to board
institute-board-preset-by = Institute
institute-board-kill = Kill {$name}
institute-board-protect = Keep {$name} alive
institute-board-posted = Posted to the board: {$title}
institute-board-removed = Taken off the board: {$title}
institute-board-accepted = Task accepted: {$title}
institute-board-gone = Someone already took that task.
institute-board-limit = You already hold {$limit} board tasks. Finish one first.
institute-board-not-yourself = That task targets you.

# #Reclamation Project - physical research points
institute-research-data-uploaded = You upload the research data to your Institute uplink.
institute-research-data-no-uplink = You have no Institute uplink to upload this to.

# #Reclamation Project - built-in Institute comms window
institute-comms-title = Institute comms
institute-comms-hint = Only Institute members hear this. You can also talk on it with :i
institute-comms-placeholder = Message to the Institute...
institute-comms-send = Send
institute-comms-listening = Listening

# #Reclamation Project - relay pad disguise and Institute-only examine lines
institute-pad-examine-secret = [color=#40E0FF]It's an Institute relay pad. Synths relay in on it. Right-click it to disguise it.[/color]
institute-pad-kit-examine-secret = [color=#40E0FF]It's a folded Institute relay pad. Use it on the floor to set it up.[/color]
institute-pad-disguise-category = Disguise
institute-pad-disguise-as = Look like: {$name}
institute-pad-disguise-remove = Remove disguise
institute-pad-list-name = Relay pad {$id}

# Overwatch: what the Institute's synths and augmented people hear
institute-overwatch-title = Institute Overwatch
institute-overwatch-hint = Watch our synths, Coursers and augmented people, and hear what they hear. The log keeps everything, even while this window is closed. Pick someone to see only what they heard, or Everyone to see it all. Nobody is told they are being watched.
institute-overwatch-empty = Nothing heard yet.
institute-overwatch-watch = Who to watch
institute-overwatch-everyone = Everyone (no camera)
institute-overwatch-you = { $name } (you)
institute-overwatch-camera = Watching: { $name }
institute-overwatch-camera-none = Pick someone on the left to see them.
institute-overwatch-filter = Who is talking:
institute-overwatch-filter-all = Anyone
institute-overwatch-line = [{ $time }] [via { $via }] { $text }
institute-overwatch-say = { $name }: "{ $message }"
institute-overwatch-whisper = { $name } whispers: "{ $message }"
institute-overwatch-radio = [{ $channel }] { $name }: "{ $message }"
# #Reclamation Project - Overwatch log access + augment section (2026-12-19)
institute-overwatch-section-institute = — Institute —
institute-overwatch-section-augment = — Augment signals —
institute-overwatch-section-pads = — Relay pads —

# #Reclamation Project - Institute cameras and fission charges on Overwatch, and the feed's zoom (user, 2026-12-27)
institute-overwatch-section-cameras = — Institute cameras —
institute-overwatch-section-charges = — Fission charges —
institute-overwatch-charge-counting = { " — " }{ $time } left
institute-overwatch-charge-idle = { " — " }not armed
institute-overwatch-charge-aftermath = { " — " }detonated, signal lost in { $seconds } s
institute-overwatch-zoom = Zoom
institute-overwatch-zoom-in = +
institute-overwatch-zoom-out = −
institute-overwatch-zoom-reset = Reset
institute-overwatch-zoom-level = x{ $level }
institute-camera-examine-secret = An Institute lens. It feeds straight into Overwatch, and nothing on the surface knows it is there.
institute-camera-item-examine-secret = An Institute lens, off the wall. Use it on a wall to put it back up.
institute-overwatch-locked = You can watch relay pads. Watching people and reading the log is only for the Director, Division Heads, the Elite Courser and the SRB Handler. Tell the Director and Heads why you need access.
institute-overwatch-locked-waiting = Request sent. Waiting for the Director or a Division Head to answer.
institute-overwatch-reason = Why do you need access?
institute-overwatch-reason-shown = "{ $reason }"
institute-overwatch-request = Request access
institute-overwatch-request-sent = Request sent
institute-overwatch-request-popup = { $name } asks for Overwatch access: "{ $reason }" Answer in your Overwatch window.
institute-overwatch-request-approved = Your Overwatch access was approved.
institute-overwatch-request-denied = Your Overwatch access was denied.
institute-overwatch-access-revoked = Your Overwatch access was taken away.
institute-overwatch-requests = Access requests
institute-overwatch-requests-none = No one is asking.
institute-overwatch-approved = Has access
institute-overwatch-approved-none = No one else.
institute-overwatch-approve = Approve
institute-overwatch-deny = Deny
institute-overwatch-revoke = Revoke

# Kill switch (Director only): shut down a Gen 3 Synth, Courser or Augmented Human and relay them to a pad
institute-killswitch = Kill switch:
institute-killswitch-button = Shut down
institute-killswitch-on = Turn on
institute-killswitch-target-on = Power returns. You can move again.
institute-killswitch-on-done = { $name } is turned back on.
institute-killswitch-confirm = Click again to confirm
institute-killswitch-no-pads = No relay pads are deployed.
institute-killswitch-target = Your kill switch fires. Everything goes dark.
institute-killswitch-done = { $name } is shut down and relayed to the pad.

# Institute tech that outsiders cannot make sense of
institute-tech-name = ???
institute-tech-unknown = You have no idea what this is.
institute-tech-beyond = You have no idea how to use this item. It is beyond your comprehension.

# The screen outsiders get. Nobody ever reads this: every word is swapped for a Technospeak term before it is shown.
institute-unreadable-tab-0 = Overview
institute-unreadable-tab-1 = Personnel
institute-unreadable-tab-2 = Research
institute-unreadable-tab-3 = Surface
institute-unreadable-page-0 =
    Status: all systems working. Power: stable.
    Today: the morning shift reports to the main hall before starting any work on the lower floors.
    Notice: samples left outside cold storage will be thrown away without warning.
    Reminder: clean the bench when you are done with it, and sign the log.
    Lockers: three, seven and nine are out of order until the next repair round.
institute-unreadable-page-1 =
    Name: unknown. Division: unknown. Rank: unknown.
    Health: normal. Sleep: poor. Diet: approved.
    Remarks: works well with others but keeps asking about the window that is not there.
    Next review: spring. Reviewer: to be decided.
institute-unreadable-page-2 =
    Trial twelve: no change after four hours in the tank.
    Trial thirteen: slight glow, a smell of burnt sugar, two broken lamps.
    Trial fourteen: repeat with half the dose and thicker gloves.
    Conclusion: promising. Ask for more glass.
institute-unreadable-page-3 =
    Weather: dust from the west, light rain later.
    Roads: the old bridge is passable on foot only.
    Trade: fresh vegetables wanted, prices are rising again.
    Wildlife: larger than last year. Avoid the river after dark.

# The Director trades caps for research points
institute-trade-caps-verb = Trade for { $points } research points ({ $rate } caps each)
institute-trade-caps-too-few = You need at least { $rate } caps.
institute-trade-caps-done = You trade { $caps } caps for { $points } research points.

# #Reclamation Project - pad cameras for everyone, caps trade box, store approval and buy log (user, 2026-12-22)
institute-overwatch-no-camera = No camera
institute-overwatch-hint-pads = Pick a relay pad to look through it. Pad cameras see through walls.
institute-trade-caps-heading = Trade caps for Research Points ({ $rate } caps each)
institute-trade-caps-have = You carry { $carried } caps and have { $saved } saved in your wallet.
institute-trade-caps-amount = How many caps
institute-trade-caps-button = Trade for { $points } RP
institute-trade-caps-failed = You need at least { $rate } caps to trade.
institute-store-locked-button = Ask ({ $price })
institute-store-asked = You asked the Director for { $item }.
institute-store-already-asked = You already asked. Wait for the Director's answer.
institute-store-request = { $name } wants to buy { $item } ({ $price } RP).
institute-store-approved = The Director approved { $item }. You can buy it once.
institute-store-denied = The Director denied { $item }.
institute-store-requests-heading = Purchase requests
institute-store-locks-heading = Locked items (need your approval)
institute-store-locks-search = Search the store to lock or unlock an item
institute-store-lock = Lock
institute-store-unlock = Unlock
institute-store-now-locked = { $item } now needs your approval.
institute-store-now-free = { $item } can be bought freely again.
institute-store-log-heading = Buy log (this round)
institute-store-log-empty = Nobody has bought anything yet.
institute-store-log-search = Search by name or item
institute-store-log-line = [{ $time }] { $name }: { $item } ({ $price } RP)
institute-overwatch-director = { $name } (Director)

# Hiding a camera, and splicing somebody else's into Overwatch (user, 2026-12-27)
institute-camera-no-wall = It has to go on a wall.
institute-overwatch-camera-invisible = { $name } (invisible)
institute-overwatch-camera-hide = Make invisible
institute-overwatch-camera-show = Make visible
institute-camera-hide = Hide it
institute-camera-show = Bring it back
institute-camera-hidden = The lens folds flat against the wall.
institute-camera-shown = The lens swivels back out.
institute-camera-splicing = You start splicing the camera's feed.
institute-camera-spliced = The camera feeds Overwatch now.
institute-camera-spliced-label = (spliced)
