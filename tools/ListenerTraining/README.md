# Local listener classifier

The app includes a nine-class linear classifier over the frozen English BGE encoder.
It runs locally on requests that the existing phrase and semantic routes could not resolve.
The app only loads the trained coefficients on demand. It never stores requests for training.
The model selects from eight existing EQ directions or Reject. The app can still abstain
even when the model has a high score. It keeps the existing intensity and gain limits.

## Data and reproducibility

Run these commands from tools/ListenerTraining with .NET 10 and Python with NumPy
(tested with NumPy 2.5.5). The initial .NET build downloads the pinned encoder as described
in the repository README. The training steps use no web service.

    python generate.py
    dotnet run -c Release -- encode
    python train.py
    dotnet run -c Release -- evaluate development
    dotnet run -c Release -- evaluate unseen

The committed train.tsv contains 5,000 synthetic English requests, one per line with
label, variant type and text. There are 500 per EQ class and 1,000 rejections.
The fixed seed produced 2,056 base prompts, 2,235 context variants and 709
typo variants. Templates share vocabulary and structure. These are not 5,000
independent listeners. Only train.tsv goes into the training pipeline. Re-encode
after editing the data. The intermediate obj/train.bin contains 384 float32 values
per row. Training fits L2-regularized multinomial logistic regression with 300
full-batch Adam steps. Coefficients are folded into a single affine projection in
ListenerWeights.json. The shipped JSON also lets the encoder tool build before training.

## Evaluation

The evaluation files use two columns, expected label and request. Both sets were written
separately from the generator. The runner checks for duplicates ignoring case, spaces and
punctuation. Related words and concepts occur across splits. The underlying pretrained
encoder has unknown pretraining exposure. Scores measure agreement with our manual labels,
including appropriate rejections. They do not measure perceived audio quality.

The 100 development prompts were fixed before building the generator. The original assistant
got 24 correct, the initial hybrid 67 with 7 opposite changes (first-pass.tsv). We used these
errors to tighten direction and topic checks. The resulting hybrid got 62 correct with 38
abstentions on supported requests (development-results.tsv).

A separate 50 prompts (40 supported and 10 unsupported) were written after that tuning.
blind-results.tsv preserves the first evaluation on these prompts. The assistant combines
the old routes, the trained head, and direction and scope checks. The classifier column is
the raw highest-scoring class without the app safeguards. Scores are uncalibrated.

| Run | Correct / 50 | Missed requests | False accepts | Opposite direction |
| --- | ---: | ---: | ---: | ---: |
| Previous app | 21 | 27 | 1 | 1 |
| Raw classifier | 39 | 0 | 4 | 5 |
| Hybrid first evaluation | 31 | 16 | 2 | 1 |
| Hybrid after review | 32 | 18 | 0 | 0 |

Opposites count bass, vocal and treble pairs. Other wrong targets are separate errors.
After review we guarded generic modifiers, incomplete directions and ambiguous depth
descriptions. The updated evaluation writes unseen-results.tsv. The same prompts now
serve as regression checks. The last row is a replay, not an independent estimate.
Use a new blind set for subsequent tuning and test with real listeners before assuming
that these results generalize. Several valid descriptions still receive no suggestion.

The previous column disables the learned fallback in the current parser. It includes
subsequent spelling and phrase changes. The recorded TSV files preserve the original
comparison. For example, correcting a misspelled bass request now gives the rules-only
path one additional correct answer on development.

## Direction follow-up

A separate author kept 50 additional synthetic English requests away from the developer
implementing the direction rules. Run `dotnet run -c Release -- evaluate direction-check`.
The two historical snapshots are direction-before.tsv and direction-after.tsv.
The directory also contains the 50 inputs in direction-check.tsv. None are training rows.
Of 40 requested changes and 10 intentional rejections, 31/50 matched before and 33/50 after.
The updated app got 23 of 40 supported requests right and asked for clarification on the
remaining 17. All 10 controls were rejected. This small check measures text routing only.
