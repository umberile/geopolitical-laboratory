# Simulation model

This describes what is simulated, in the order it happens each hour. The numbers behind the rules are
design estimates in `RulesDef`, and a scenario can change them. They are not calibrated against
historical battles, so a result says what this model does, not what would have happened.

| When | System | What it does |
| --- | --- | --- |
| Daily | Economy | Adds production, scaled by the home industry still held. Losses lower war support |
| Every 6 hours | Intelligence | Updates what each country believes about its enemies |
| Daily | Politics | Home front, tension, incidents, mobilization, crises, wars, sanctions, peace, nuclear decisions |
| Daily | Leadership | Chooses a stance and a national objective |
| Every 6 hours | Theater command | Each headquarters rests, attacks, covers gaps, concentrates |
| Every 6 hours | Air power | Every wing chooses and flies one mission |
| Hourly | Withdrawal | Re-routes retreats whose destination has fallen |
| Hourly | Combat | Resolves battles and decides who gives way |
| Hourly | Movement | Moves formations and changes control. Land lost lowers war support by the share of the people who live on it |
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

## Politics

Only a scenario with a `politics` section has any of this. Without one, countries fight the wars the
scenario lists and nothing else.

**At home.** Every country has a stability and an economy, both compared with undisturbed peace. The economy
loses what war, sanctions or a partner's ruin cut from its trade, what mobilization costs, and what is
destroyed. Hardship, occupation, reservists away from home, an unpopular war and devastation lower stability.
Below 35% unrest spreads. Below 20% the government falls, and the next one may be bolder or more careful,
and less loyal to its alliance.

**Between countries.** Each pair has an opinion, a tension and a normal value for both, to which they slowly
return. Incidents happen at random, more often when tension is high. They raise tension between the two
countries, and less between their allies. Reservists being called up alarm a rival whatever the reason, so
fear can feed itself.

**Crises** begin when tension passes 60%. Each side then raises the stakes, stands firm or looks for a way out,
depending on its boldness, its odds, what it fears, and a mood that lasts for days.

**War.** Every day each leadership weighs a war against every country it could reach. It goes to war when the
reasons for outweigh the reasons against. The country page shows the same list, with the same numbers.

| For | Against |
| --- | --- |
| A claim, or homeland held by the other side | Nuclear retaliation, by the enemy or its ally |
| Hostility | The weight of the decision itself |
| Fear of being struck first | Treaties and armistices |
| Favourable balance of forces | Unfavourable balance of forces |
| | Trade at stake, reservists still at home, unrest, weak support, another war |

**Alliances.** When a war starts, each ally decides by its commitment, public support and opinion of the
country that asks. An ally that was attacked is easier to follow than one that started the war. An ally
that stays out loses the other's trust, and an alliance that has come to mean nothing is left.

**Sanctions** cut 70% of the trade between two countries and hurt both. A country imposes them on a hostile
rival or an aggressor when it can bear the cost.

**Peace.** Losses, poor prospects, failing support, unrest, devastation, nuclear danger, stalemate and goals
already reached make a side willing. Two tired sides sign an armistice where the armies stand. A single
ally can leave on its own.

**Mobilization.** Formations can be partly manned in peace. A call-up fills them over the days the country
needs, costs part of the economy, and eases again only when the danger has clearly passed.

## Air power

A wing has a type of aircraft, a base and a range. Every six hours it does one thing: controls the air,
supports a battle, attacks roads and troops behind the front, or attacks an enemy base. Fighter strength
fades with distance from the base, and the share each side has over a region decides how well attacks there
work and how many aircraft are lost. Support can add or remove part of a side's strength in battle but does not
win one alone. A wing whose base falls flies to the nearest friendly one, and leaves some aircraft behind.

## Nuclear weapons

Using them is a political decision with steps: none, a threat, use against armies, an all-out attack. A
leadership at war compares its desperation with its restraint. Homeland or an ally overrun, a lost capital, a
destroyed army and enemy use add to the first. The enemy's own weapons add to the second. Allies take a step
one after another, a day apart. An all-out attack needs far more than use against armies, above all while the enemy
could destroy the attacker's cities in return, so escalation can stop at any step.

A strike kills soldiers of both sides and civilians, wrecks roads and bases, and leaves lasting devastation.
In an all-out attack each side that can answer does so in the same hour, and the simulation continues with
what is left. The effects are deliberately coarse. There is no fallout, famine or change of climate.

## Known simplifications

- An armistice only stops the fighting where the armies stand. Nobody trades land, pays or disarms. Formations
  caught behind the other side's lines are let through to their own at once.
- A country is one leadership. There are no parties, elections, coups or dissenting ministers.
- Alliances are only left, never made, unless an intervention adds a member.
- Trade is a yearly value between two countries. No goods, ships or routes can be blocked.
- Without a `politics` section an alliance always holds and a war lasts to the end of the run.
- Occupied depots cannot be used.
- There is no weather or war at sea, air defences belong to formations, and nothing arrives from outside
  the map except a country's stocks, production and recruits.
- A headquarters is an organization, not a place. It cannot be attacked, and orders arrive at once.
- Combat between two regions is resolved separately in each direction.
- When countries from three or more sides meet in one battle, losses are shared within each side.
