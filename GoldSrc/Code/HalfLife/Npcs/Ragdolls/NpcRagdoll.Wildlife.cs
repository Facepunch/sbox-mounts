namespace GoldSrc.HalfLife;

internal static partial class NpcRagdoll
{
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
