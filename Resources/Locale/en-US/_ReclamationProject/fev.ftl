# #Reclamation Project - FEV strains.

mixing-verb-institute-biolab = Institute bio-lab

reagent-name-fev-super-mutant-strain = FEV (super mutant strain)
reagent-desc-fev-super-mutant-strain = Bright green and warm to the touch. It wants to make you bigger.
reagent-name-fev-mutation-strain = FEV (mutation strain)
reagent-desc-fev-mutation-strain = Bright green. Nobody knows what it will change.
reagent-name-fev-curling-13 = Curling-13
reagent-desc-fev-curling-13 = A bright green bio-weapon. It tears apart anything FEV has touched.
reagent-name-fev-healing-strain = FEV (healing strain)
reagent-desc-fev-healing-strain = Bright green. Rebuilds the body all at once.
reagent-name-fev-sickness-strain = FEV (sickness strain)
reagent-desc-fev-sickness-strain = Bright green. Makes people sick enough to slow them down, never enough to kill.
reagent-name-fev-shapeshifter-strain = FEV (shapeshifter strain)
reagent-desc-fev-shapeshifter-strain = Bright green, and it never sits still. Made from Shapeshifter cells to kill Shapeshifters.
reagent-name-fev-decay-strain = FEV (decay strain)
reagent-desc-fev-decay-strain = Bright green, and it eats at your genes. Even a little of it hurts, so it works as a gas too.
reagent-name-fev-weakened-virus = weakened virus
reagent-desc-fev-weakened-virus = A pale green culture. The FEV in it barely moves.
reagent-name-fev-cure = FEV Cure
reagent-desc-fev-cure = Bright green. Stops the Forced Evolutionary Virus in its tracks.
reagent-name-gene-mender = gene mender
reagent-desc-gene-mender = The best Cellular (genetic) damage healer there is. Works even on the dead.

fev-strain-guidebook-supermutant = Every 20u is one dose. Turns you into a Super Mutant: always and for good on the FEV whitelist, otherwise a 50% chance for this round only (or you get sick).
fev-strain-guidebook-mutation = Every 20u is one dose. Gives one random mutation, good or bad.
fev-strain-guidebook-curling13 = Does 2.5 Cellular damage per 1u to humans, and four times that to super mutants, ghouls and other FEV creatures.
fev-strain-guidebook-healing = Every 20u is one dose. Heals all damage at once.
fev-strain-guidebook-sickness = Every 20u is one dose. Gives the FEV Sickness.
fev-strain-guidebook-decay = Does 2 Cellular (genetic) damage per 1u to anyone with blood. Works injected or breathed in as gas.
fev-strain-guidebook-cure = Every 20u is one dose. Stops every FEV strain and turns a Super Mutant back into a human.

fev-strain-guidebook-shapeshifter = 20u kills a Shapeshifter for good after 30 seconds of tripping, whatever form they are in. Once it starts, nothing stops it. Does nothing to anyone else.

fev-strain-shapeshifter-start = Your cells forget what shape they are. The colours start to scream.
fev-strain-shapeshifter-end = Your body comes apart from the inside. There is no coming back from this.
fev-strain-healed = Your whole body knits itself back together.
fev-strain-mutated = Something in your body changes.
fev-strain-rejected = Your body fights the virus. You feel horribly sick.
fev-strain-cured = A cold calm spreads through you. The virus is gone.

disease-fev-sickness-name = FEV Sickness
disease-fev-sickness-popup = Your head swims and your muscles ache.
fev-sickness-ache = Everything aches.

fev-biolab-verb-category = Temperature
fev-biolab-set = Hold at {$temp} K
fev-biolab-set-popup = The bio-lab holds the beaker at {$temp} K.
fev-biolab-off = Heater off
fev-biolab-off-popup = The bio-lab stops heating and cooling.
fev-biolab-examine-set = It is holding the beaker at [color=cyan]{$temp} K[/color].
fev-biolab-examine-off = Its heater is off.
fev-biolab-recipe-slot = Recipe book
fev-biolab-mix = Mix
fev-biolab-chemmaster = Open ChemMaster
fev-biolab-helper = What can I make?
fev-biolab-helper-none = Nothing you can make from what's in the beaker.
fev-biolab-helper-header = The bio-lab can make these from what's in the beaker:
fev-biolab-helper-popup = {$count} {$count ->
    [one] recipe
   *[other] recipes
} you can make (listed in chat).
fev-biolab-no-beaker = Put a beaker in first.
fev-biolab-auto-category = Auto-make
fev-biolab-auto-need-int = You need {$int} Intelligence to work the auto-make.
fev-biolab-auto-not-in-book = That recipe isn't in the recipe book.
fev-biolab-auto-start = Auto-make started: {$steps} {$steps ->
    [one] step
   *[other] steps
}.
fev-biolab-auto-step = Step {$step} of {$steps}: {$name}.
fev-biolab-auto-done = Auto-make done: {$name}.
fev-biolab-examine-book = A recipe book is inside with [color=cyan]{$count}[/color] {$count ->
    [one] recipe
   *[other] recipes
} it can auto-make.
fev-biolab-examine-no-book = No recipe book inside. Put in a book or paper and it writes down what you make.
fev-biolab-examine-auto = Auto-make running: {$left} {$left ->
    [one] step
   *[other] steps
} left.
fev-biolab-auto-short = Not enough in the machine for { $name }. Load more and try again.
