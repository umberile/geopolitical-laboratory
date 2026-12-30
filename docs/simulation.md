# Simulation model

This describes what the first milestone simulates, in the order it happens each hour. All numbers are
design estimates in `RulesDef`. They are not calibrated against historical battles.

| When | System | What it does |
| --- | --- | --- |
| Daily | Economy | Adds production, scaled by the home industry still held. Losses lower war support |
| Every 6 hours | Intelligence | Updates what each country believes about its enemies |
| Daily | Leadership | Chooses a stance and a national objective |
| Every 6 hours | Theater command | Rests, attacks, covers gaps, concentrates |
| Hourly | Withdrawal | Re-routes retreats whose destination has fallen |
| Hourly | Combat | Resolves battles and decides who gives way |
| Hourly | Movement | Moves formations and changes control |
| Hourly, delivery every 6 hours | Logistics | Burns and delivers fuel and ammunition |
| Hourly, replacements daily | Recovery | Wear, rest, digging in, repair and replacements |

## Combat

Attackers stay in their own region and press into the target. Material strength comes from tanks,
carriers, artillery and people. It is multiplied by organization, morale, fatigue, readiness, skill,
ammunition and fuel, then by terrain, fortification, entrenchment, river crossings, fighting on two
fronts and attacks from several directions. Terrain limits how many formations can fight at once.

Each hour both sides lose organization, people and equipment according to the ratio of power. Chance
moves the hourly result by up to 15%. It averages out and seldom decides a battle.

- A defender retreats when its organization breaks. Low morale makes that happen sooner.
- An attacker stops when it is exhausted, out of fuel or ammunition, or has been clearly losing for a
  day.
- A formation with nowhere to go fights on and finally surrenders.
- The battle is won when an attacker enters the region, not when the defence breaks.
- Defenders still leaving at that moment are overrun and lose people and equipment.
- A formation reduced below a twentieth of its strength is removed.

Retreats are explained from the hour they happened. Won and failed battles are explained from the
average of the whole battle, because the last hour mostly shows the collapse.

Fighting and marching wear down readiness and maintenance. Rest and supplies restore them, and good
maintenance speeds up repairs.

## Supply

Tonnage starts in national depots and follows connections to each formation. A delivery is limited by
the narrowest of these: distance from the depot, the roads on the way, the depot's output, and what
the nation has left. Roads are shared, fighting damages them, and the emptiest formations are served
first. The binding limit is recorded, so a formation can say why it is short.

## Decisions

- **Leadership** compares its own strength with what it believes about the enemy, and its boldness
  decides which odds are good enough. Low stocks, failing public support or a worn-down army hold it
  back.
- **Theater command** belongs to one country. It counts on allies only as far as its commitment to them.
- **Formations** decide for themselves when to retreat, abandon an attack or surrender.

A command that has just failed to take a region wants better odds before it tries again. The memory
fades over ten days. Leaders also blend new reports with what they already believed, so one bad
estimate does not change national policy.

Terrain, roads and fortifications are treated as public knowledge, and a command assumes the enemy has
dug in for as long as it has held a region. Commands never see the enemy's organization, supply or
morale. Regions in contact give a noisy count.
Deeper regions are seen now and then, and otherwise the last report grows stale.

## Known simplifications

- War support is the only political variable, and nobody can negotiate. A war continues until the end
  of the run unless an intervention ends it.
- Neutral countries stay neutral.
- Allies share territory and roads but not depots, and occupied depots cannot be used.
- There is no air power, weather, naval movement or nuclear escalation.
- There are no headquarters formations, so command relationships are national.
- Combat between two regions is resolved separately in each direction.
- When countries from three or more sides meet in one battle, losses are shared within each side.
