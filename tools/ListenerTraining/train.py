"""Fit a nine-way softmax classifier on frozen local BGE embeddings."""
import os
os.environ["OPENBLAS_NUM_THREADS"] = "1"
import json
from pathlib import Path
import numpy as np

root = Path(__file__).parent
rows = [line.split("\t") for line in (root/"train.tsv").read_text(encoding="utf-8").splitlines()]
labels = sorted({row[0] for row in rows})
assert len(rows) == 5000 and len(labels) == 9
x = np.fromfile(root/"obj/train.bin", dtype="<f4").reshape(len(rows), 384).astype(float)
assert np.allclose(np.linalg.norm(x, axis=1), 1, atol=1e-4)
y = np.eye(len(labels))[[labels.index(row[0]) for row in rows]]

# Full-batch regularized multinomial logistic regression. Fixed iterations, no test input.
mean = x.mean(axis=0)
features = np.column_stack(((x-mean)*20, np.ones(len(x))))
w = np.zeros((features.shape[1], len(labels)))
m = np.zeros_like(w)
v = np.zeros_like(w)
for step in range(1, 301):
    logits = features @ w
    p = np.exp(logits - logits.max(axis=1, keepdims=True))
    p /= p.sum(axis=1, keepdims=True)
    grad = features.T @ (p-y) / len(y)
    grad[:-1] += .0006*w[:-1]
    m = .9*m + .1*grad
    v = .999*v + .001*grad**2
    w -= .025*(m/(1-.9**step))/(np.sqrt(v/(1-.999**step))+1e-8)

# Fold scaling and centering into a single affine map for the desktop app.
weights = w[:-1]*20
bias = w[-1] - mean @ weights
model = {label: [round(float(n), 6) for n in [bias[i], *weights[:,i]]] for i, label in enumerate(labels)}
target = root.parents[1]/"src/AutoEqualizer.Core/Personalization/ListenerWeights.json"
target.write_text(json.dumps(model, separators=(",",":"))+"\n", encoding="utf-8", newline="\n")
print("Training agreement (not test accuracy):", (p.argmax(1)==y.argmax(1)).mean())
print("Model bytes:", target.stat().st_size)
