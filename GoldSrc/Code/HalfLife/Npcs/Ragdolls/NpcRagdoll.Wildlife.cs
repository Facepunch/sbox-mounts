namespace GoldSrc.HalfLife;

internal static partial class NpcRagdoll
{
	static List<Part> Gonarch() =>
	[
		new( "Bip01 Pelvis", -1, Box( 110, new( 4, -8, 0 ), new( 10, 13, 42 ) ), default ),
		new( "Bip01 Spine", 0, Box( 420, new( 65, -4, 0 ), new( 64, 26, 65 ) ), Ball( 10, 8 ) ),
		new( "Bip01 L Leg", 0, Limb( 55, 17, -1, 49, 15 ), Ball( 42, 18 ) ),
		new( "Bip01 L Leg1", 2, Limb( 30, 52, 3, 112, 9 ), Hinge( -65, 35 ) ),
		new( "Bip01 R Leg", 0, Limb( 55, 18, 0, 49, 15 ), Ball( 42, 18 ) ),
		new( "Bip01 R Leg1", 4, Limb( 30, 52, 4, 112, 9 ), Hinge( -65, 35 ) ),
		new( "Bip01 L Arm1", 1, Limb( 48, 22, 1, 51, 14 ), Ball( 45, 20 ) ),
		new( "Bip01 L Arm2", 6, Limb( 28, 43, 2, 110, 9 ), Hinge( -35, 75 ) ),
		new( "Bip01 R Arm1", 1, Limb( 48, 20, -4, 51, 14 ), Ball( 45, 20 ) ),
		new( "Bip01 R Arm2", 8, Limb( 28, 42, -4, 110, 9 ), Hinge( -35, 75 ) ),
		new( "Bone01", 1, Box( 55, new( 0, -18, -2 ), new( 26, 17, 24 ) ), Ball( 18, 12 ) ),
		new( "Bone03", 10, Box( 80, new( 0, -9, -2 ), new( 30, 24, 28 ) ), Ball( 22, 16 ) ),
	];

	static List<Part> Rat() =>
	[
		new( "Bip01 Pelvis", -1, Box( 0.6f, new( 0, -0.5f, 0 ), new( 2.6f, 1.6f, 2 ) ), default ),
		new( "Bip01 Spine3", 0, Box( 0.5f, new( 0, 0, 0 ), new( 2, 1.5f, 1.5f ) ), Ball( 24, 18 ) ),
		new( "Bip01 Head", 1, Box( 0.2f, new( 1.5f, 0, 0 ), new( 1.6f, 1.4f, 1.2f ) ), Ball( 35, 22 ) ),
	];

	static List<Part> Bloater() =>
	[
		new( "Dummy01", -1, Box( 4, new( 2, -3, 0 ), new( 5, 7, 4 ) ), default ),
		new( "Bone34", 0, Box( 1.5f, new( -6, -1, 0 ), new( 5, 1.5f, 4 ) ), Ball( 35, 20 ) ),
		new( "Bone35", 1, Box( 1.5f, new( 4, 1.5f, 0 ), new( 7, 1.5f, 5 ) ), Ball( 32, 18 ) ),
		new( "Bone36", 2, Box( 1, new( -5, 1, 0 ), new( 7, 1, 7 ) ), Ball( 32, 18 ) ),
		new( "Bone37", 3, Box( 1, new( 7, 3, 0 ), new( 6, 2, 5 ) ), Ball( 35, 22 ) ),
	];
}
