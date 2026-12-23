namespace BlackOps2;

/// <summary>What a zombie can lose.</summary>
[Flags]
public enum Gibs { None = 0, RightArm = 1, LeftArm = 2, RightLeg = 4, LeftLeg = 8, Head = 16, Legs = RightLeg | LeftLeg }
