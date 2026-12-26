# DXDecompiler

Source is pinned from [`spacehamster/DXDecompiler`](https://github.com/spacehamster/DXDecompiler)
at commit `e7c32662bbf5909e0a80f12e9d07f510bfd0e220` (2021-02-22). It is distributed under
the MIT License; see `LICENSE`.

This is generic DXBC parsing/decompilation tooling. No BONELAB shader source, bytecode,
or other BONELAB asset is included here. The runtime mount reads shader data from the
player's local game installation and compiles derived results into s&box's client-local
shader cache.

Local modifications for s&box's sandbox: null-safe handling of Unity-stripped RDEF
reflection data, operand negation/abs modifier output, sandbox-safe numeric unions and
enum description helpers, and removal of debug/reflection APIs unavailable to game code.
