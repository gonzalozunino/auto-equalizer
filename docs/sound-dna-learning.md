# Sound DNA 2.0: learning from saved edits

This page was started before any new learning rule was written. The plan below was committed first, so that the goal
couldn't move to fit the result.

## The question

With **Learn from saved presets** on, the app keeps the last 12 saved changes for an output and shifts the factory
presets a little in the same direction. When a genre has fewer than three changes of its own, it uses all of them,
whatever genre they came from. Can one genre bias every other genre, and can that be avoided without giving up on
listeners who do want the same thing everywhere?

## Plan, fixed before tuning

**Rules compared**
- *None*: never learns.
- *Reference*: the current rule, copied into the tests (`ReferenceEstimator`) and checked against the app's own figures.
- *Candidate*: the new rule. It keeps the reference's amounts (mean change times net votes / 12, up to ±1 dB), so it can
  only win by choosing better evidence, not by being bolder or shyer.

**Listeners.** Each one has a known wanted change per genre and band, and saves edits that show it imperfectly.
`Listeners.cs` holds 13 development families and 14 held-out ones, with 400 listeners each. Seeds start at 1,000,000
for development and 77,000,000 for the held-out set. Held-out families use other taste shapes, other noise and other
habits. They run once, after the candidate is final.

**Measures.** The saves are replayed one by one. After each one, all 11 genres and 10 bands are compared with what the
listener wants. A band is *wanted* from 0.5 dB up, and *neutral* below 0.25 dB; anything between is left out. A genre is
*unseen* until it has a saved edit. A band counts as moved from 0.05 dB up. Averages give every listener the same weight,
and differences between rules are paired by listener, with 95% intervals.

**Adoption rule.** The candidate is recommended only if every check passes on the held-out set:
1. In the trap families, the average change on neutral bands of unseen genres is at least 25% lower, and the interval
   of the difference is below zero.
2. The share of wanted bands moved the wrong way is not worse: at most 0.5 points at the top of the interval overall, and at
   most 2 points in any family.
3. In every family with a shared taste and saves in two or more genres: the error on wanted bands grows by 0.10 dB at
   most (top of the interval), bands moved the right way drop by 10 points at most, and the median listener needs at
   most two more saves.
4. Neutral bands in edited genres get at most 0.02 dB worse.
5. The error on tastes that belong to one genre grows by 0.10 dB at most.

**Families that can't decide it.** If every save is in one genre, a listener who wants it everywhere and one who wants
it only there leave exactly the same history. Any rule must fail one of them. Those *ambiguous* families are reported,
not judged, and the price is stated.
