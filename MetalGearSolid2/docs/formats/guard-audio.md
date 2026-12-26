# Guard audio

The mount reads seven short calls from the installed US Master Collection aft-deck bank at `us/stage/w00a/pk000000.sdx`. The offsets in [GuardAudio](../../Code/Formats/GuardAudio.cs) are specific to that bank. If the file is missing or its size and header differ, the guards continue silently.

Each 16-byte SPU ADPCM frame yields 28 mono samples. The first byte encodes the predictor and shift, the second holds flags, and the remaining fourteen bytes carry low then high signed nibbles. Each clip starts with zero predictor history. The mount plays these samples at 16 kHz through spatial sound streams and synthesizes the rifle report separately. Clip choices and playback rate are approximations.

No game audio is included in the repository.
