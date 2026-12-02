namespace GoldSrc.HalfLife;

internal static partial class NpcRagdoll
{
	record struct Anatomy( Shape Pelvis, Shape Chest, Shape Head, Shape Thigh, Shape Calf, Shape Foot, Shape UpperArm, Shape Forearm, Shape Hand );

	// Prefer hand-authored ragdolls here. Half-Life has few enough characters to tune and test each one individually.
	// A generator can fit shapes to hitboxes, but tuning the shape and mass of each limb by hand gives us better control
	// over how the character folds on impact and settles on the ground.
	// Mass in kilograms, offsets and dimensions in bone-local inches. Boxes use half extents.
	static readonly Anatomy Scientist = new(
		Pelvis:   Box( 13.5f, new( 1, 0, 0 ),     new( 6.5f, 4.2f, 6 ) ),
		Chest:    Box( 25.1f, new( 7, 1, 0 ),     new( 7, 4.3f, 6.5f ) ),
		Head:     Box( 10.6f, new( 5, 0.7f, 0 ),  new( 4.8f, 4.2f, 4.3f ) ),
		Thigh:    Limb( 11.4f, 9, -1, 18, 3.4f ),
		Calf:     Limb( 9.4f, 8, -0.8f, 16, 2.6f ),
		Foot:     Box( 2.2f, new( 1.8f, 2.8f, -1 ), new( 1.7f, 4.8f, 2 ) ),
		UpperArm: Limb( 5.7f, 6, -0.5f, 12, 2.3f ),
		Forearm:  Limb( 3.4f, 5.5f, -0.5f, 11, 2 ),
		Hand:     Box( 1, new( 2.4f, 0, 0 ), new( 2.2f, 1.4f, 1.6f ) )
	);

	static readonly Anatomy ScientistHd = Scientist with
	{
		Chest = Box( 25.1f, new( 6.5f, 1, 0 ), new( 6.3f, 4.3f, 5.8f ) ),
		Head = Box( 10.6f, new( 3.5f, 0.7f, 0 ), new( 4.3f, 4.2f, 3.8f ) ),
		Hand = Box( 1, new( 3, 0, 0 ), new( 2.8f, 1.4f, 1.6f ) )
	};

	static readonly Anatomy Barney = new(
		Pelvis:   Box( 13.8f, new( 0, 1, 0 ), new( 8.5f, 5.5f, 6.5f ) ),
		Chest:    Box( 32.5f, new( 6, 1, 0 ), new( 6, 6, 8 ) ),
		Head:     Box( 9.2f, new( 5, 1.5f, 0 ), new( 5.4f, 4.8f, 4.4f ) ),
		Thigh:    Limb( 12.3f, 9, -1, 18, 3.8f ),
		Calf:     Limb( 7.2f, 8.5f, -1, 17, 3.2f ),
		Foot:     Box( 3.2f, new( 3, 2.8f, -1 ), new( 2.8f, 5.3f, 2.5f ) ),
		UpperArm: Limb( 3.5f, 4, -1, 10, 3 ),
		Forearm:  Limb( 2.5f, 5.4f, 0, 10.8f, 2.4f ),
		Hand:     Box( 1, new( 2.4f, 0, 0 ), new( 2.2f, 1.4f, 1.6f ) )
	);

	static readonly Anatomy BarneyHd = Barney with
	{
		Chest = Box( 32.5f, new( 6.5f, 1, 0 ), new( 7, 6, 8 ) ),
		UpperArm = Limb( 3.5f, 5.5f, -1, 12, 3 )
	};

	static readonly Anatomy Player = new(
		Pelvis:   Box( 10, new( 0, 0.5f, 0 ), new( 4, 4.5f, 6 ) ),
		Chest:    Box( 24, new( 3, 0, 0 ), new( 7, 5.5f, 7 ) ),
		Head:     Box( 5, new( 4, 0.5f, 0 ), new( 4, 4, 3 ) ),
		Thigh:    Limb( 8, 8.5f, 0, 17, 3.2f ),
		Calf:     Limb( 4, 8.5f, 0, 17, 2.6f ),
		Foot:     Box( 1.5f, new( 1.5f, 3, 0 ), new( 2, 4.7f, 2.2f ) ),
		UpperArm: Limb( 3, 5, 0.5f, 12, 2.3f ),
		Forearm:  Limb( 2, 5, 0.5f, 10, 2 ),
		Hand:     Box( 0.8f, new( 1.5f, 0, 0 ), new( 1.5f, 1.3f, 2.4f ) )
	);
}
