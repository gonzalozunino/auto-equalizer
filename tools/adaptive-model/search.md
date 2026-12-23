# Search for a rule that beats the fixed rules: protocol

Written and committed before the first attempt.

- **Development families:** every family of the first two experiments, plus 40 generated ones. Each attempt draws its own
  random half of them to set its levels, and is checked on the other half.
- **Sealed families:** 10 written by hand and 40 generated from other seeds, in `SealedSources.cs` and
  `FamilyGenerator.cs`. No attempt sees them. They are run once an attempt has been chosen, and every time they are run
  is reported. Once used, they can't confirm another attempt.
- **Stop** at 15 attempts, or after 3 in a row that bring nothing better.

A candidate passes a set of families if, compared with the fixed rules on the same sessions:

1. Mixed listening: no more false activations in total, and at most 1 point more in each band.
2. Every other kind of listening: at most 2 points more false activations, in total and in each band.
3. Recall in mixed listening (+6 and +9 dB) is no lower for bass and no lower for highs. In every other kind of
   listening (+9 dB) it is at most 2 points lower in either band.
4. With a fault, the wrong band is cut in at most 1 point more of the tracks, in each direction.
5. The gain in recall is clear in at least one band: the 95% interval from drawing the families again stays above zero.

The final candidate has to pass on both sealed sets. Listeners who play *only* bass-heavy or *only* bright music are
reported too, but don't count: with these measurements their music and a fault are the same thing.

## Chosen before the sealed run

Attempt 8 of 9. Attempts 7, 8 and 9 met conditions 1 to 4 on the families they weren't tuned on. When the development
families are drawn again 24 times (`search compare`), attempt 8 meets them in 24 draws, attempt 7 in 22 and attempt 9 in 21.

## Added after the sealed run

- The sealed families were run once, with attempt 8 only, and both sets passed: [results-search.md](results-search.md).
- Attempt 1 had also met conditions 1 to 4 on its other half, with a gain of 0.3 points at most. It wasn't compared.
- The tuning code was made faster between attempts 7 and 8, by giving up early on rules that fail. That changed what attempt 7
  picked, so rules now have to fail by more than 3 points for that. All nine attempts were then run again and gave their
  first results. The levels of attempt 8 were never changed.
