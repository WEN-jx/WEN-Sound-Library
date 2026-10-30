# YAMNet ONNX Model — Provenance & License

- Model: `yamnet.onnx` — ONNX export of Google YAMNet (AudioSet, 521 classes).
  - Source: https://huggingface.co/audiomagic/yamnet-onnx
  - Upstream: google/yamnet (tensorflow/models, research/audioset/yamnet)
  - License: Apache 2.0 (Copyright 2022 Google LLC)
  - Converted with tf2onnx (opset 15); weights unchanged.
- Labels: `yamnet_class_map.csv` — copied verbatim from the upstream SavedModel assets.

用途：WEN Sound Library V4「AI 识别」功能，完全离线 CPU 推理，不联网上传任何音频。
