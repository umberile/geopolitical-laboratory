# Simulation model

This describes what is simulated, in the order it happens each hour. The numbers behind the rules are
design estimates in `RulesDef`, and a scenario can change them. They are not calibrated against
historical battles, so a result says what this model does, not what would have happened.

| When | System | What it does |
| --- | --- | --- |
| Daily | Economy | Adds production, scaled by the home industry still held. Losses lower war support |
| Every 6 hours | Intelligence | Updates what each country believes about its enemies |
| Daily | Leadership | Chooses a stance and a national objective |
| Every 6 hours | Theater command | Each headquarters rests, attacks, covers gaps, concentrates |
| Hourly | Withdrawal | Re-routes retreats whose destination has fallen |
| Hourly | Combat | Resolves battles and decides who gives way |
| Hourly | Movement | Moves formations and changes control |
| Hourly, delivery every 6 hours | Logistics | Uses up and delivers supplies |
| Hourly, replacements daily | Recovery | Wear, rest, digging in, repair and replacements |

## Combat

Attackers stay in their own region and press into the target. Material strength comes from people
and from whatever equipment the scenario defines, such as tanks or shields. It is multiplied by
organization, morale, fatigue, readiness, skill and each supply the scenario defines, then by terrain,
fortification, entrenchment, river crossings, fighting on two fronts and attacks from several
directions. Each further command without a common superior costs a side 4% of its power, up to 12%. Terrain limits how many formations can fight at once.

Each hour both sides lose organization, people and equipment according to the ratio of power. Chance
moves the hourly result by up to 15%. It averages out and seldom decides a battle.

- A defender retreats when its organization breaks. Low morale makes that happen sooner.
- An attacker stops when it is exhausted, out of a supply it needs, or has been clearly losing for a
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

A depot can be shared with named allies. They use its output, but the supplies come from their own stocks.
All countries wait in one line for roads and depots, and the emptiest formations are served first.

## Decisions

- **Leadership** compares its own strength with what it believes about the enemy, and its boldness
  decides which odds are good enough. Low stocks, failing public support or a worn-down army hold it
  back.
  An ally's occupied land is a goal too, weighed by commitment to the alliance.
- **Headquarters** plan for their own formations, within their sector and what lies near it. Each can
  have its own objectives, boldness and wanted odds, and can answer to another headquarters, even an
  ally's. A country without any plans as one. Commands count on allies only as far as their commitment.
- **National command** fills threatened gaps that no headquarters, its own or an ally's, looks after.
- **Formations** decide for themselves when to retreat, abandon an attack or surrender.

A command that has just failed to take a region wants better odds before it tries again. The memory
fades over ten days. Leaders also blend new reports with what they already believed, so one bad
estimate does not change national policy.

A command assumes that a pocket with no way out loses 3% of its strength a day, unless there is a depot inside,
so pockets are reduced in time. A country guards its own capital if it has a formation to spare, and starving formations are only
sent toward better supply.

Terrain, roads and fortifications are treated as public knowledge, and a command assumes the enemy has
dug in for as long as it has held a region. Commands never see the enemy's organization, supply or
morale. Regions in contact give a noisy count.
Deeper regions are seen now and then, and otherwise the last report grows stale.

## Known simplifications

- War support is the only political variable, and nobody can negotiate. A war continues until the end
  of the run unless an intervention ends it.
- Neutral countries stay neutral. An alliance of mutual defence always holds, and nobody leaves it.
- Occupied depots cannot be used.
- There is no air power, weather, naval movement or nuclear escalation, and nothing arrives from outside
  the map except a country's stocks, production and recruits.
- A headquarters is an organization, not a place. It cannot be attacked, and orders arrive at once.
- Combat between two regions is resolved separately in each direction.
- When countries from three or more sides meet in one battle, losses are shared within each side.
