namespace GoldSrc.HalfLife;

internal static partial class NpcRagdoll
{
	static Shape Capsule( float mass, Vector3 center, float halfSegment, float radius ) => new( mass, center, Vector3.Forward * halfSegment, radius );
	static Limit Ball( float swing, float min, float max ) => new( LimbFrame, swing, min, max );

	static List<Part> CreatureParts( string path ) => path switch
	{
		"valve/models/hgrunt.mdl" => Soldier(),
		"valve_hd/models/hgrunt.mdl" => Soldier( true ),
		"valve/models/hassassin.mdl" => Assassin(),
		"valve/models/zombie.mdl" => Zombie(),
		"valve_hd/models/zombie.mdl" => Zombie( true ),
		"valve/models/islave.mdl" => Vortigaunt(),
		"valve_hd/models/islave.mdl" => Vortigaunt( true ),
		"valve/models/agrunt.mdl" => AlienGrunt(),
		"valve_hd/models/agrunt.mdl" => AlienGrunt(),
		"valve/models/headcrab.mdl" => Headcrab(),
		"valve/models/baby_headcrab.mdl" => BabyHeadcrab(),
		"valve/models/controller.mdl" => Controller(),
		"valve/models/houndeye.mdl" => Houndeye(),
		"valve_hd/models/houndeye.mdl" => Houndeye(),
		"valve/models/bullsquid.mdl" => Bullsquid(),
		"valve_hd/models/bullsquid.mdl" => BullsquidHd(),
		"valve/models/icky.mdl" => Ichthyosaur(),
		"valve/models/big_mom.mdl" => Gonarch(),
		"valve/models/bigrat.mdl" => Rat(),
		"valve/models/floater.mdl" => Bloater(),
		_ => null
	};

	static List<Part> Soldier( bool hd = false ) =>
	[
		new( "Bip01 Pelvis", -1, Box( 7, new( 2.1f, -0.3f, 0 ), new( 2.9f, 6, 8.5f ) ), default ),
		new( "Bip01 Spine1", 0, Box( 56.2f, new( 8.7f, -3.1f, 0.2f ), new( 10, 11, 10.7f ) ), Ball( 27.5f, -60, 60 ) ),
		new( hd ? "Bip01 R UpperArm" : "Bip01 R Arm1", 1, Capsule( 2.3f, new( 4.6f, 1.6f, 0 ), 2.5f, 3.1f ), Ball( 54.5f, 0, 0 ) ),
		new( hd ? "Bip01 L UpperArm" : "Bip01 L Arm1", 1, Capsule( 2.3f, new( 4.1f, 1.6f, 0.4f ), 2.5f, 3.1f ), Ball( 48.5f, 0, 0 ) ),
		new( hd ? "Bip01 L Forearm" : "Bip01 L Arm2", 3, Box( 1.2f, new( 5.1f, 1.1f, 0.3f ), new( 5, 2.8f, 3.7f ) ), Hinge( -4, 120 ) ),
		new( "Bip01 L Hand", 4, Box( 1, new( 3.9f, -0.4f, 0.4f ), new( 3.8f, 2.6f, 2.4f ) ), Ball( 63.5f, -60, 60 ) ),
		new( hd ? "Bip01 R Forearm" : "Bip01 R Arm2", 2, Box( 1.2f, new( 6, 1.2f, 0.1f ), new( 5, 2.8f, 3.7f ) ), Hinge( -4, 120 ) ),
		new( "Bip01 R Hand", 6, Box( 1, new( 4.8f, 0.1f, -0.6f ), new( 3.6f, 2.3f, 2.4f ) ), Ball( 63.5f, -60, 60 ) ),
		new( hd ? "Bip01 R Thigh" : "Bip01 R Leg", 0, Capsule( 8.3f, new( 6.9f, 0, -0.4f ), 3.4f, 4.9f ), Ball( 50, -20, 25 ) ),
		new( hd ? "Bip01 R Calf" : "Bip01 R Leg1", 8, Capsule( 7.3f, new( 9.5f, 0.4f, -0.4f ), 4.9f, 4.1f ), Hinge( -4, 95 ) ),
		new( "Bip01 Head", 1, Box( 7.8f, new( 6.8f, 0.2f, 0.1f ), new( 5.3f, 6.2f, 5 ) ), Ball( 25, -20, 20 ) ),
		new( hd ? "Bip01 L Thigh" : "Bip01 L Leg", 0, Capsule( 8.3f, new( 6.7f, 0.1f, 0.4f ), 3.4f, 4.9f ), Ball( 50, -20, 25 ) ),
		new( hd ? "Bip01 L Calf" : "Bip01 L Leg1", 11, Capsule( 7.3f, new( 9.5f, 0.4f, 0.1f ), 4.9f, 4.1f ), Hinge( -4, 95 ) ),
		new( "Bip01 L Foot", 12, Box( 2.1f, new( 1.1f, 3.5f, 0.1f ), new( 2.3f, 6.5f, 2.9f ) ), Hinge( -35, 15 ) ),
		new( "Bip01 R Foot", 9, Box( 2.1f, new( 0.9f, 3.5f, -0.1f ), new( 2.3f, 6.5f, 2.9f ) ), Hinge( -35, 15 ) ),
	];

	static List<Part> Assassin() =>
	[
		new( "Bip01 Pelvis", -1, Box( 16.4f, new( 3.4f, 0.2f, -0.3f ), new( 5.7f, 4, 6.5f ) ), default ),
		new( "Bip01 Spine1", 0, Box( 20.6f, new( 6.5f, -0.6f, 0 ), new( 6.9f, 5, 5.5f ) ), Ball( 60, -45, 45 ) ),
		new( "Bip01 R Arm1", 1, Capsule( 2.3f, new( 5.5f, 0.2f, 0.7f ), 3.2f, 2.6f ), Ball( 55, 0, 0 ) ),
		new( "Bip01 L Arm1", 1, Capsule( 2.3f, new( 5, -0.3f, -0.8f ), 3.4f, 2.4f ), Ball( 55, 0, 0 ) ),
		new( "Bip01 L Arm2", 3, Capsule( 1, new( 5.1f, 0.1f, -0.8f ), 3.3f, 1.8f ), Ball( 47.5f, -30, 30 ) ),
		new( "Bip01 L Hand", 4, Box( 1, new( 1.6f, 0.3f, 0 ), new( 2, 1.7f, 1.7f ) ), Ball( 60, -40, 40 ) ),
		new( "Bip01 R Arm2", 2, Capsule( 1, new( 5.9f, -0.3f, 0.2f ), 3.2f, 1.8f ), Ball( 50, -30, 30 ) ),
		new( "Bip01 R Hand", 6, Box( 1, new( 2.3f, 0.6f, 0.2f ), new( 1.8f, 1.9f, 1.9f ) ), Ball( 60, -40, 40 ) ),
		new( "Bip01 R Leg", 0, Capsule( 9.7f, new( 10.2f, 0.4f, 0 ), 4.4f, 3.4f ), Ball( 60, -20, 20 ) ),
		new( "Bip01 R Leg1", 8, Capsule( 5.9f, new( 9.9f, -0.4f, 0.1f ), 7.4f, 2.4f ), Ball( 45, -10, 10 ) ),
		new( "Bip01 Head", 1, Box( 6.9f, new( 3.8f, 1.3f, -0.3f ), new( 4.6f, 4.9f, 3.3f ) ), Ball( 50, -60, 60 ) ),
		new( "Bip01 L Leg", 0, Capsule( 9.7f, new( 10.2f, 0.4f, 0.3f ), 4.4f, 3.4f ), Ball( 60, -20, 20 ) ),
		new( "Bip01 L Leg1", 11, Capsule( 5.9f, new( 9.9f, -0.4f, 0.3f ), 7.4f, 2.4f ), Ball( 45, -10, 10 ) ),
		new( "Bip01 L Foot", 12, Box( 1.1f, new( 1.4f, 2.1f, 0.5f ), new( 1.5f, 4.2f, 1.6f ) ), Ball( 52.5f, -30, 30 ) ),
		new( "Bip01 R Foot", 9, Box( 1.1f, new( 1.4f, 2.1f, -0.2f ), new( 1.5f, 4.2f, 1.6f ) ), Ball( 52.5f, -30, 30 ) ),
	];

	static List<Part> Zombie( bool hd = false ) =>
	[
		new( "Bip01 Pelvis", -1, Box( 10.7f, new( 1.2f, 1.5f, -0.1f ), new( 5, 5.4f, 6 ) ), default ),
		new( "Bip01 Spine2", 0, Box( 34.3f, new( 3.6f, 0.4f, -0.2f ), new( 8.4f, 6.8f, 8 ) ), Ball( 32.5f, -60, 60 ) ),
		new( hd ? "Bip01 R UpperArm" : "Bip01 R Arm1", 1, Capsule( 3.4f, new( 7.4f, -0.5f, -0.3f ), 5.1f, 2.5f ), Ball( 54.5f, -30, 15 ) ),
		new( hd ? "Bip01 L UpperArm" : "Bip01 L Arm1", 1, Capsule( 3.4f, new( 7.3f, -0.5f, 0.4f ), 5.3f, 2.3f ), Ball( 48.5f, -15, 30 ) ),
		new( hd ? "Bip01 L Forearm" : "Bip01 L Arm2", 3, Capsule( 1.6f, new( 6.5f, 0.2f, 0.3f ), 5.1f, 1.7f ), Ball( 60, 0, 0 ) ),
		new( "Bip01 L Hand", 4, Box( 9.1f, new( 6.3f, 3.5f, -1.6f ), new( 7.7f, 6.4f, 7.5f ) ), Ball( 80, -60, 60 ) ),
		new( hd ? "Bip01 R Forearm" : "Bip01 R Arm2", 2, Capsule( 1.6f, new( 6.6f, 0.2f, 0.3f ), 4.9f, 1.9f ), Ball( 60, 0, 0 ) ),
		new( "Bip01 R Hand", 6, Box( 9.1f, new( 6.4f, 2.1f, 1.6f ), new( 7.9f, 6.4f, 7.1f ) ), Ball( 80, -60, 60 ) ),
		new( hd ? "Bip01 R Thigh" : "Bip01 R Leg", 0, Capsule( 7.5f, new( 9.1f, -1, -0.5f ), 3.8f, 3.7f ), Ball( 50, -20, 25 ) ),
		new( hd ? "Bip01 R Calf" : "Bip01 R Leg1", 8, Capsule( 5.4f, new( 7.7f, -1.8f, -0.2f ), 4.1f, 3 ), Hinge( -4, 95 ) ),
		new( "Bip01 Head", 1, Box( 13.6f, new( 3.7f, 0.4f, 1.4f ), new( 4.2f, 6.1f, 5.4f ) ), Ball( 25, -20, 20 ) ),
		new( hd ? "Bip01 L Thigh" : "Bip01 L Leg", 0, Capsule( 7.5f, new( 8.9f, -1, 0.4f ), 3.8f, 4 ), Ball( 50, -20, 25 ) ),
		new( hd ? "Bip01 L Calf" : "Bip01 L Leg1", 11, Capsule( 5.4f, new( 7.7f, -1.8f, -0.3f ), 4.1f, 3 ), Hinge( -4, 95 ) ),
		new( "Bip01 L Foot", 12, Box( 1.2f, new( 0.4f, 2.4f, -0.7f ), new( 1.4f, 5, 1.7f ) ), Ball( 30, -30, 30 ) ),
		new( "Bip01 R Foot", 9, Box( 1.2f, new( 0.5f, 2.4f, -0.2f ), new( 1.4f, 5, 1.7f ) ), Ball( 30, -30, 30 ) ),
	];

	static List<Part> Vortigaunt( bool hd = false ) =>
	[
		new( "Bip01 Pelvis", -1, Box( 13.1f, new( 2.1f, -1.8f, 0.3f ), new( 9.6f, 10.1f, 7.1f ) ), default ),
		new( "Bip01 Spine2", 0, Box( 42.7f, new( 5.8f, 1.2f, 0 ), new( 15.5f, 12.8f, 10.3f ) ), Ball( 40, -80, 80 ) ),
		new( hd ? "Bip01 R UpperArm" : "Bip01 R Arm1", 1, Capsule( 4.1f, new( 10.5f, -0.1f, 0.3f ), 7.4f, 4.2f ), Ball( 57.5f, -30, 30 ) ),
		new( hd ? "Bip01 R Forearm" : "Bip01 R Arm2", 2, Capsule( 2.1f, new( 8.2f, -0.3f, -0.1f ), 3.8f, 3.6f ), Ball( 60, 0, 0 ) ),
		new( "Bip01 R Hand", 3, Capsule( 3.2f, new( 10.3f, 1.2f, -0.4f ), 3.9f, 4 ), Ball( 63.5f, -60, 60 ) ),
		new( hd ? "Bip01 L UpperArm" : "Bip01 L Arm1", 1, Capsule( 4.1f, new( 10.4f, -0.2f, -0.6f ), 7.3f, 4.3f ), Ball( 57.5f, -30, 30 ) ),
		new( hd ? "Bip01 L Forearm" : "Bip01 L Arm2", 5, Capsule( 2.1f, new( 8.3f, -0.4f, -0.2f ), 3.7f, 3.6f ), Ball( 60, 0, 0 ) ),
		new( "Bip01 L Hand", 6, Capsule( 3.2f, new( 10.4f, 1.4f, 0.2f ), 3.8f, 4 ), Ball( 63.5f, -60, 60 ) ),
		new( "Bone05", 1, Box( 4.7f, new( -4.6f, -10.8f, 0.1f ), new( 8.2f, 11.7f, 3 ) ), Ball( 60, -45, 45 ) ),
		new( hd ? "Bip01 R Thigh" : "Bip01 R Leg", 0, Capsule( 5.4f, new( 7.5f, -1.1f, -0.1f ), 4.5f, 5.2f ), Ball( 50, -20, 25 ) ),
		new( hd ? "Bip01 R Calf" : "Bip01 R Leg1", 9, Capsule( 1.7f, new( 7.4f, 0, 0.1f ), 5.4f, 2.7f ), Hinge( -70, 25 ) ),
		new( "Bip01 Head", 1, Box( 11.5f, new( 5.3f, 0.6f, 0.1f ), new( 7.3f, 8.5f, 7.2f ) ), Ball( 35, -45, 45 ) ),
		new( hd ? "Bip01 L Thigh" : "Bip01 L Leg", 0, Capsule( 5.4f, new( 7.5f, -1.1f, 0.1f ), 4.5f, 5.2f ), Ball( 50, -20, 25 ) ),
		new( hd ? "Bip01 L Calf" : "Bip01 L Leg1", 12, Capsule( 1.7f, new( 7.4f, 0, 0 ), 5.4f, 2.7f ), Hinge( -70, 25 ) ),
		new( "Bip01 L Foot", 13, Box( 5, new( 5.5f, 4.2f, -1.1f ), new( 4, 10.4f, 8.3f ) ), Ball( 25, -20, 20 ) ),
		new( "Bip01 R Foot", 10, Box( 5, new( 5.5f, 4.2f, 1.1f ), new( 4, 10.4f, 8.3f ) ), Ball( 35, -20, 20 ) ),
	];

	static List<Part> AlienGrunt() =>
	[
		new( "Bip01 Pelvis", -1, Box( 17.2f, new( 0.9f, -3.9f, -0.1f ), new( 10.9f, 12.2f, 12 ) ), default ),
		new( "Bip01 Spine1", 0, Box( 56.8f, new( 14.2f, -3.9f, -0.2f ), new( 14.2f, 14, 17.7f ) ), Ball( 40, -35, 35 ) ),
		new( "Bip01 R Arm1", 1, Capsule( 16.8f, new( 8.1f, 1.6f, -0.4f ), 6.2f, 8.4f ), Ball( 70, -40, 30 ) ),
		new( "Bip01 R Arm2", 2, Capsule( 16.1f, new( 18.8f, 0, 0.4f ), 11.1f, 7.8f ), Ball( 47.5f, -30, 30 ) ),
		new( "Bip01 L Arm1", 1, Box( 16.8f, new( 8.7f, 1.7f, 1.4f ), new( 14.8f, 7.4f, 9.8f ) ), Ball( 70, -30, 40 ) ),
		new( "Bip01 L Arm2", 4, Capsule( 16.1f, new( 18.2f, -0.2f, 0.1f ), 10.8f, 7.9f ), Ball( 47.5f, -30, 30 ) ),
		new( "Bone07", 1, Box( 1.4f, new( -6.3f, -3.6f, 0.2f ), new( 7.1f, 6.2f, 2.5f ) ), Ball( 50, -35, 35 ) ),
		new( "Bip01 Head", 1, Box( 11.6f, new( 6.1f, 0.3f, 0 ), new( 7.4f, 14.9f, 6.5f ) ), Ball( 15, -20, 20 ) ),
		new( "Bip01 R Leg", 0, Box( 9.1f, new( 11.2f, -0.3f, 0.1f ), new( 11.3f, 8.3f, 6.2f ) ), Ball( 50, -40, 25 ) ),
		new( "Bip01 R Leg1", 8, Box( 3.1f, new( 5, 0.4f, -0.1f ), new( 6.9f, 4.8f, 5.3f ) ), Ball( 42.5f, -30, 30 ) ),
		new( "Bone08", 6, Box( 7, new( -11.2f, 0.1f, 0.2f ), new( 13.1f, 8, 8.5f ) ), Ball( 55, -60, 60 ) ),
		new( "Bip01 L Leg", 0, Box( 9.1f, new( 11.5f, -0.5f, -0.1f ), new( 11.6f, 8.3f, 6.6f ) ), Ball( 50, -25, 40 ) ),
		new( "Bip01 L Leg1", 11, Box( 3.1f, new( 5.9f, 0.3f, -0.2f ), new( 7.2f, 5.1f, 5.6f ) ), Ball( 42.5f, -30, 30 ) ),
		new( "Bip01 L Foot", 12, Box( 7.9f, new( 6.9f, 9.6f, 0.1f ), new( 5, 12.5f, 6.9f ) ), Ball( 50, 0, 0 ) ),
		new( "Bip01 R Foot", 9, Box( 7.9f, new( 6.6f, 9.7f, 0.1f ), new( 5, 12.5f, 6.9f ) ), Ball( 50, 0, 0 ) ),
	];

	static List<Part> Headcrab() =>
	[
		new( "Bip01 Pelvis", -1, Box( 3.4f, new( -2.7f, 1, -0.1f ), new( 4.2f, 1.4f, 4.2f ) ), default ),
		new( "Bip01 Spine", 0, Box( 21.1f, new( 8.7f, -1.1f, -0.1f ), new( 7.1f, 6.6f, 4.5f ) ), Hinge( 0, 0 ) ),
		new( "Bone05", 1, Box( 1, new( -0.1f, -3.6f, 0.1f ), new( 1.2f, 2.9f, 1.5f ) ), Ball( 55, -60, 60 ) ),
		new( "Bone06", 2, Box( 1, new( -0.5f, -2.6f, -2.2f ), new( 1.2f, 3.6f, 2.9f ) ), Ball( 30, -70, 20 ) ),
		new( "Bone03", 1, Box( 1, new( 0.3f, -3.7f, 0 ), new( 1.2f, 2.9f, 1.5f ) ), Ball( 55, -60, 60 ) ),
		new( "Bip01 R Leg", 0, Capsule( 1, new( 3.2f, -0.2f, -0.2f ), 1.7f, 1.7f ), Ball( 35, -20, 20 ) ),
		new( "Bip01 R Leg1", 5, Box( 1, new( 3.4f, -0.3f, 0.3f ), new( 2.3f, 1.6f, 1.2f ) ), Hinge( -20, 90 ) ),
		new( "Bip01 R Foot", 6, Box( 1, new( 0.1f, 1.4f, 0.5f ), new( 0.4f, 2, 1.2f ) ), Hinge( -15, 50 ) ),
		new( "Bip01 L Leg", 0, Capsule( 1, new( 3.1f, -0.2f, 0.3f ), 1.7f, 1.7f ), Ball( 35, -20, 20 ) ),
		new( "Bip01 L Leg1", 8, Box( 1, new( 3.4f, -0.3f, -0.1f ), new( 2.3f, 1.6f, 1.2f ) ), Hinge( -20, 90 ) ),
		new( "Bip01 L Foot", 9, Box( 1, new( 0.1f, 1.4f, -0.3f ), new( 0.4f, 2, 1.2f ) ), Hinge( -15, 50 ) ),
		new( "Bone08", 4, Box( 1, new( 0.3f, -2.4f, -2.3f ), new( 1.2f, 3.6f, 2.9f ) ), Ball( 30, -70, 20 ) ),
	];

	static List<Part> BabyHeadcrab() =>
	[
		new( "Bip01 Pelvis", -1, Box( 1.9f, new( -1.3f, 0.5f, -0.1f ), new( 1.2f, 0.8f, 1.9f ) ), default ),
		new( "Bip01 Spine", 0, Box( 17.6f, new( 4.2f, 1.3f, 0 ), new( 2.8f, 2.1f, 2.5f ) ), Hinge( -20, 20 ) ),
		new( "Bone05", 1, Box( 1, new( 0, -1.6f, -0.2f ), new( 0.7f, 1.9f, 0.4f ) ), Ball( 60, -60, 60 ) ),
		new( "Bone06", 2, Box( 1, new( -0.2f, -1.3f, -1.2f ), new( 0.4f, 1.6f, 1.3f ) ), Ball( 30, -75, 40 ) ),
		new( "Bone03", 1, Box( 1, new( 0.1f, -1.7f, -0.2f ), new( 0.7f, 1.9f, 0.4f ) ), Ball( 60, -60, 60 ) ),
		new( "Bip01 R Leg", 0, Box( 1, new( 1.7f, 0.6f, -0.2f ), new( 1.2f, 1.1f, 0.8f ) ), Ball( 35, -20, 20 ) ),
		new( "Bip01 R Leg1", 5, Capsule( 1, new( 1.5f, -0.1f, 0.2f ), 1.2f, 0.6f ), Hinge( -10, 60 ) ),
		new( "Bip01 L Leg", 0, Box( 1, new( 1.7f, 0.6f, 0.4f ), new( 1.2f, 1.1f, 0.8f ) ), Ball( 35, -20, 20 ) ),
		new( "Bip01 L Leg1", 7, Capsule( 1, new( 1.5f, -0.1f, -0.1f ), 1.2f, 0.6f ), Hinge( -10, 60 ) ),
		new( "Bone08", 4, Box( 1, new( 0.1f, -1.3f, -1.2f ), new( 0.4f, 1.6f, 1.3f ) ), Ball( 30, -75, 40 ) ),
	];

	static List<Part> Controller() =>
	[
		new( "Bip01 Pelvis", -1, Box( 1, new( 0.8f, -0.2f, -0.1f ), new( 6.6f, 4.8f, 3.8f ) ), default ),
		new( "Bip01 Spine1", 0, Box( 4.9f, new( 6.2f, -1.4f, -0.1f ), new( 8.2f, 7.9f, 10 ) ), Ball( 42.5f, -45, 45 ) ),
		new( "Bip01 Head", 1, Box( 22.9f, new( 10.6f, -6, -0.6f ), new( 14.5f, 14.4f, 14.9f ) ), Ball( 20, -20, 20 ) ),
		new( "Bone13", 2, Box( 2.4f, new( 5, 9.3f, -0.7f ), new( 7.8f, 9.4f, 12.8f ) ), Ball( 32.5f, -30, 10 ) ),
		new( "Bone01", 2, Box( 3.5f, new( 4.9f, 9, 0.2f ), new( 8.9f, 9.4f, 12.9f ) ), Ball( 37.5f, -15, 15 ) ),
		new( "Bip01 R Arm1", 1, Capsule( 1, new( 6.4f, 0, 0.3f ), 4.6f, 3 ), Ball( 40, -40, 40 ) ),
		new( "Bip01 R Arm2", 5, Capsule( 1.9f, new( 14.8f, 0.1f, 0.9f ), 9.3f, 5.9f ), Ball( 50, -40, 40 ) ),
		new( "Bip01 L Arm1", 1, Capsule( 1, new( 6.4f, -0.1f, -0.3f ), 4.6f, 3 ), Ball( 40, -40, 40 ) ),
		new( "Bip01 L Arm2", 7, Capsule( 1.9f, new( 15, 0.5f, -1.1f ), 9.3f, 5.9f ), Ball( 50, -40, 40 ) ),
		new( "Bone25", 1, Capsule( 1, new( -13.3f, -2.5f, -0.1f ), 9.4f, 4 ), Ball( 89, -60, 60 ) ),
		new( "Bip01 R Leg", 0, Capsule( 1, new( 4.9f, -0.6f, 0.5f ), 3.2f, 3.8f ), Ball( 45, -20, 20 ) ),
		new( "Bip01 R Leg1", 10, Capsule( 1, new( 8.7f, 0.9f, -0.6f ), 6.2f, 4 ), Ball( 50, -40, 40 ) ),
		new( "Bip01 L Leg", 0, Capsule( 1, new( 4.9f, -0.6f, -0.5f ), 3.2f, 3.8f ), Ball( 45, -20, 20 ) ),
		new( "Bip01 L Leg1", 12, Capsule( 1, new( 8.5f, 1.3f, 0.6f ), 6.1f, 4 ), Ball( 50, -40, 40 ) ),
		new( "Bone07", 2, Box( 2.7f, new( -5.1f, 9, 0 ), new( 8.3f, 9.4f, 12.8f ) ), Ball( 32.5f, -30, 10 ) ),
	];

	static List<Part> Houndeye() =>
	[
		new( "Bip01 Pelvis", -1, Box( 8.9f, new( 3.9f, 3.3f, -0.1f ), new( 10.3f, 10.7f, 9 ) ), default ),
		new( "Bip01 Spine1", 0, Box( 30, new( 16.5f, -1.4f, 0.3f ), new( 13.8f, 12.5f, 12 ) ), Ball( 30, -30, 30 ) ),
		new( "Bip01 L Arm1", 1, Capsule( 1.7f, new( 10.1f, 0.4f, -0.5f ), 7.5f, 4.3f ), Ball( 40, -30, 30 ) ),
		new( "Bip01 L Arm2", 2, Capsule( 1, new( 6, 0.5f, 0.9f ), 2, 2.4f ), Ball( 60, -30, 30 ) ),
		new( "Bip01 R Arm1", 1, Capsule( 1.7f, new( 10.1f, 0.4f, 0.6f ), 7.5f, 4.3f ), Ball( 40, -30, 30 ) ),
		new( "Bip01 L Leg", 0, Capsule( 2.2f, new( 14.4f, 0.2f, 3.8f ), 6.2f, 4.8f ), Ball( 45, -30, 30 ) ),
		new( "Bip01 R Arm2", 4, Capsule( 1, new( 6, 0.5f, -0.9f ), 2, 2.4f ), Ball( 60, -30, 30 ) ),
	];

	static List<Part> Bullsquid() =>
	[
		new( "Bip01 Pelvis", -1, Box( 28, new( -1.5f, -4.8f, -0.3f ), new( 11.2f, 10.6f, 16.2f ) ), default ),
		new( "Bip01 Tail", 0, Box( 19.2f, new( 16.3f, -0.3f, -0.2f ), new( 15.1f, 8.7f, 14.4f ) ), Ball( 35, -30, 30 ) ),
		new( "Bip01 Spine", 0, Box( 28.2f, new( 15.2f, 0.8f, 0 ), new( 12.3f, 11.4f, 18.1f ) ), Ball( 47.5f, -35, 35 ) ),
		new( "Bip01 Neck", 2, Box( 13, new( 16.6f, -2.1f, -0.7f ), new( 14.1f, 9.7f, 16.9f ) ), Ball( 20, -30, 30 ) ),
		new( "Bip01 R Leg", 0, Box( 7.2f, new( 9.1f, 1.2f, 0.5f ), new( 11.1f, 12.6f, 7.1f ) ), Ball( 42.5f, -40, 20 ) ),
		new( "Bip01 R Leg1", 4, Box( 3.9f, new( 10.4f, -0.9f, -0.4f ), new( 12.7f, 8.3f, 6 ) ), Ball( 35, -35, 35 ) ),
		new( "Bip01 Tail2", 1, Capsule( 3.4f, new( 17, 0.5f, 0 ), 11.5f, 5.5f ), Ball( 50, -30, 30 ) ),
		new( "Bip01 L Leg", 0, Box( 7.2f, new( 9.1f, 1.2f, -0.4f ), new( 11.1f, 12.6f, 7.1f ) ), Ball( 42.5f, -20, 40 ) ),
		new( "Bip01 L Leg1", 7, Box( 3.9f, new( 10.4f, -0.9f, 0.5f ), new( 12.7f, 8.3f, 6 ) ), Ball( 35, -35, 35 ) ),
		new( "Bip01 L Foot", 8, Box( 1, new( 1.9f, 6, -0.1f ), new( 2.3f, 6.6f, 3.8f ) ), Ball( 45, -20, 20 ) ),
		new( "Bip01 R Foot", 5, Box( 1, new( 1.9f, 6, 0 ), new( 2.3f, 6.6f, 3.8f ) ), Ball( 45, -20, 20 ) ),
	];

	static List<Part> BullsquidHd() =>
	[
		new( "Bip01 Pelvis", -1, Box( 28, new( -1.5f, -4.8f, -0.3f ), new( 11.2f, 10.6f, 16.2f ) ), default ),
		new( "Bone39", 0, Box( 19.2f, new( 0, 10, 0 ), new( 11, 10, 7 ) ), Ball( 35, -30, 30 ) ),
		new( "Bip01 Spine", 0, Box( 28.2f, new( 15.2f, 0.8f, 0 ), new( 12.3f, 11.4f, 18.1f ) ), Ball( 47.5f, -35, 35 ) ),
		new( "Bip01 Neck", 2, Box( 13, new( 16.6f, -2.1f, -0.7f ), new( 14.1f, 9.7f, 16.9f ) ), Ball( 20, -30, 30 ) ),
		new( "Bip01 R Thigh", 0, Box( 7.2f, new( 9.1f, 1.2f, 0.5f ), new( 11.1f, 12.6f, 7.1f ) ), Ball( 42.5f, -40, 20 ) ),
		new( "Bip01 R Calf", 4, Box( 3.9f, new( 10.4f, -0.9f, -0.4f ), new( 12.7f, 8.3f, 6 ) ), Ball( 35, -35, 35 ) ),
		new( "Bone42", 1, Box( 3.4f, new( 0, 11, 0 ), new( 5, 11, 4 ) ), Ball( 50, -30, 30 ) ),
		new( "Bip01 L Thigh", 0, Box( 7.2f, new( 9.1f, 1.2f, -0.4f ), new( 11.1f, 12.6f, 7.1f ) ), Ball( 42.5f, -20, 40 ) ),
		new( "Bip01 L Calf", 7, Box( 3.9f, new( 10.4f, -0.9f, 0.5f ), new( 12.7f, 8.3f, 6 ) ), Ball( 35, -35, 35 ) ),
		new( "Bip01 L Foot", 8, Box( 1, new( 1.9f, 6, -0.1f ), new( 2.3f, 6.6f, 3.8f ) ), Ball( 45, -20, 20 ) ),
		new( "Bip01 R Foot", 5, Box( 1, new( 1.9f, 6, 0 ), new( 2.3f, 6.6f, 3.8f ) ), Ball( 45, -20, 20 ) ),
	];

	static List<Part> Ichthyosaur() =>
	[
		new( "Bip01 Pelvis", -1, Box( 16.2f, new( 15.2f, 0.3f, -0.4f ), new( 15.4f, 18.2f, 12.2f ) ), default ),
		new( "Bip01 Tail", 0, Box( 9, new( 16.6f, -0.3f, -0.2f ), new( 22.1f, 14.6f, 10.3f ) ), Ball( 40, -30, 30 ) ),
		new( "Bip01 Tail1", 1, Capsule( 2.1f, new( 25.9f, -0.8f, -0.3f ), 20.7f, 4.6f ), Ball( 45, -30, 30 ) ),
		new( "Bip01 Spine2", 0, Box( 53.2f, new( 32.7f, 5, -0.6f ), new( 32, 23.4f, 22.8f ) ), Ball( 40, -35, 35 ) ),
		new( "Bip01 R Arm1", 3, Box( 6.3f, new( 3.6f, 1.7f, -1 ), new( 16, 12.5f, 10.5f ) ), Ball( 30, -30, 30 ) ),
		new( "Bip01 R Arm2", 4, Capsule( 1, new( 8.2f, -0.1f, -0.5f ), 5.9f, 6.5f ), Ball( 45, -30, 30 ) ),
		new( "Bip01 R Hand", 5, Box( 1, new( 7.1f, 8, 0.9f ), new( 7.3f, 12.4f, 5.7f ) ), Ball( 52.5f, -30, 30 ) ),
		new( "Bip01 L Arm1", 3, Box( 6.3f, new( 6.5f, 1.7f, 0.1f ), new( 16.3f, 12, 10.5f ) ), Ball( 30, -30, 30 ) ),
		new( "Bip01 L Arm2", 7, Capsule( 1, new( 6.9f, 0.2f, -0.1f ), 6.1f, 6.3f ), Ball( 45, -30, 30 ) ),
		new( "Bip01 L Hand", 8, Box( 1, new( 4.8f, 0.3f, 6.2f ), new( 8.2f, 6.8f, 12.8f ) ), Ball( 52.5f, -30, 30 ) ),
		new( "Bip01 Head", 3, Box( 17.3f, new( 16.4f, -3.9f, 0.1f ), new( 15.5f, 28.8f, 15.3f ) ), Ball( 20, -20, 20 ) ),
		new( "Bip01 Tail3", 2, Capsule( 1, new( 18.7f, -1, -0.4f ), 12.9f, 5 ), Ball( 40, -30, 30 ) ),
	];
}
