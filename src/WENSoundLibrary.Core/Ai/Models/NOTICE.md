# YAMNet ONNX Model — Provenance & License

- Model: `yamnet.onnx` — ONNX export of Google YAMNet (AudioSet, 521 classes).
  - Source: https://huggingface.co/audiomagic/yamnet-onnx
  - Upstream: google/yamnet (tensorflow/models, research/audioset/yamnet)
  - License: Apache 2.0 (Copyright 2022 Google LLC)
  - Converted with tf2onnx (opset 15); weights unchanged.
- Labels: `yamnet_class_map.csv` — copied verbatim from the upstream SavedModel assets.

用途：WEN Sound Library V4「AI 识别」功能，完全离线 CPU 推理，不联网上传任何音频。

---

# CED-mini ONNX Model — Provenance & License

- Model: `ced/ced-mini.onnx` — ONNX export of CED-mini (AudioSet, 527 classes).
  - Source: https://huggingface.co/mispeech/ced-mini
  - Paper: "Consistent Ensemble Distillation for Robust Audio Tagging" (Dinkel et al., 2023)
  - Upstream code: https://github.com/RicherMans/CED
  - License: Apache 2.0 (per the model repository)
  - The exported graph takes a raw 16 kHz mono waveform (`[1, N]`, N ≤ 160000) and returns
    per-class scores (`[1, 527]`); the mel front-end is baked into the graph.
- Labels: `ced/labels.json` — the 527 AudioSet display names, extracted verbatim from the
  model repository's `config.json` (`id2label`).

用途：WEN Sound Library V10「AI 识别」的默认模型，纯本地 CPU 推理，不联网上传任何音频。
