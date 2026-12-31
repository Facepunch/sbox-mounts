namespace IWEngine.WorldAtWar;

/// <summary>What a zombie can lose. Without its guts it also has no left arm.</summary>
[Flags]
public enum Gibs { None = 0, RightArm = 1, LeftArm = 2, RightLeg = 4, LeftLeg = 8, Head = 16, Guts = 32, Legs = RightLeg | LeftLeg }
