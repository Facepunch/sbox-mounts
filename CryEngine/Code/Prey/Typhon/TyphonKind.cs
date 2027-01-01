using System;
using System.Collections.Generic;
using System.Linq;

namespace Prey;

/// <summary>What a kind of Typhon gives off, to whoever comes close.</summary>
internal enum Aura { None, Fire, Electric, Ether }

/// <summary>What a nest grows on.</summary>
internal enum Clings { Floor, Wall, Ceiling }

/// <summary>What a button does for a player: one of these moves, whichever suits.</summary>
internal sealed record Control( string Button, string Key, string Label, params string[] Moves )
{
	public static Control Left( string label, params string[] moves ) => new( "attack1", "Left mouse", label, moves );
	public static Control Right( string label, params string[] moves ) => new( "attack2", "Right mouse", label, moves );
	public static Control R( string label, params string[] moves ) => new( "Reload", "R", label, moves );
	public static Control Two( string label, params string[] moves ) => new( "Slot2", "2", label, moves );
	public static Control F( string label, params string[] moves ) => new( "Flashlight", "F", label, moves );
}

/// <summary>
/// A kind of Typhon: what it looks like, how it's built and what it can do. Sizes and speeds are in metres. Health is a
/// tenth of the game's, like damage.
/// </summary>
internal sealed record TyphonKind( string Id, string Title, Rig Rig, string Character, float Health ) : CreatureKind( Id, Title, Rig, Character, Health )
{
	/// <summary>How close it likes to be to whom it fights.</summary>
	public float Distance { get; init; } = 1.6f;

	public Aura Aura { get; init; }

	/// <summary>What a player does with it.</summary>
	public Control[] Controls { get; init; } = Array.Empty<Control>();

	/// <summary>It takes over machines, and not minds.</summary>
	public bool Machines { get; init; }

	/// <summary>It can pass itself off as a thing.</summary>
	public bool Mimics { get; init; }

	/// <summary>It isn't seen, other than for a moment as it does something or is hurt.</summary>
	public bool Unseen { get; init; }

	/// <summary>Something around it takes the first hit for it, and comes back after a while.</summary>
	public bool Shield { get; init; }

	/// <summary>How high it jumps for a player, if it does at all, and how fast it goes. What hovers does so slowly by itself.</summary>
	public float Jump { get; init; } = 1.5f;
	public float PlayRun => Gait == Gait.Hover ? RunSpeed * 1.5f : RunSpeed;
	public float PlaySprint => Gait == Gait.Hover ? RunSpeed * 3 : RunSpeed * Sprints;
	public float Sprints { get; init; } = 1.4f;

	/// <summary>It never stays put in a fight: it darts about whom it's after, and off to the side of what's coming.</summary>
	public bool Darts { get; init; }

	/// <summary>It hides and waits for whom it can't get at.</summary>
	public bool Lurks { get; init; }

	/// <summary>It's full of so many cystoids, and hangs on this. Its other skin is for when it's about to burst.</summary>
	public int Swarm { get; init; }
	public Clings Clings { get; init; }
	public string Lit { get; init; }
	public override IEnumerable<MaterialKey> LooseKeys => Lit is null ? base.LooseKeys : new[] { new MaterialKey( Lit, 1 ), new MaterialKey( Lit, 2 ) };

	/// <summary>The kind it looks like, when that's another one.</summary>
	public string Like { get; init; }
	public override string Look => Like ?? Id;

	/// <summary>It flies at people and goes off.</summary>
	public bool Suicidal { get; init; }

	public static TyphonKind Get( string id ) => All.FirstOrDefault( x => x.Id == id );

	const string LeftHand = "tentacle13D_jnt", RightHand = "tentacle13C_jnt";

	/// <summary>From one of the game's scenes, and not from its own animations.</summary>
	const string Scene = "/Cutscenes/psychotronics/Sq03/Psychotronics_Sq03A_MimicExtract_", Parting = "/Cutscenes/SimulationLabs/sq14/SimulationLabs_Sq14_MimicDuplication_";

	static Move[] MimicMoves( float damage ) => new[]
	{
		// A limb out to the side, some with the whole of it after that
		new Move( "side_left", MoveKind.Strike, "Combat/Melee/Combat_Melee_Left_A" ) { Hits = new[] { 0.57f }, Bone = LeftHand, Radius = 0.5f, Damage = damage, Near = 0.8f, Far = 3.4f, Rest = 2, Weight = 0.35f, Rate = 1.25f, Side = 90 },
		new Move( "side_left_b", MoveKind.Strike, "Combat/Melee/Combat_Melee_Left_B" ) { Hits = new[] { 0.62f }, Bone = RightHand, Radius = 0.5f, Damage = damage, Near = 2.5f, Far = 4.5f, Rest = 3, Weight = 0.35f, Rate = 1.2f, Side = 90 },
		new Move( "side_right", MoveKind.Strike, "Combat/Melee/Combat_Melee_Right_A" ) { Hits = new[] { 0.61f }, Bone = "tentacle13A_jnt", Radius = 0.5f, Damage = damage, Near = 0.8f, Far = 2.8f, Rest = 2, Weight = 0.35f, Rate = 1.25f, Side = -90 },
		new Move( "side_right_b", MoveKind.Strike, "Combat/Melee/Combat_Melee_Right_B" ) { Hits = new[] { 0.85f }, Bone = LeftHand, Radius = 0.5f, Damage = damage, Far = 2.4f, Rest = 3, Weight = 0.35f, Rate = 1.3f, Side = -90 },
		// From where nobody can do much about it
		Taunt( "a" ), Taunt( "b" ), Taunt( "e" ),
		Climb( "climb_low", "Mantle/Combat_Mantle_Low" ), Climb( "climb_medium", "Mantle/Combat_Mantle_Medium" ), Climb( "climb_high", "Mantle/Combat_Mantle_High" ),
		Climb( "down_low", "ClimbDown/Combat_ClimbDown_Low" ), Climb( "down_medium", "ClimbDown/Combat_ClimbDown_Medium" ), Climb( "down_high", "ClimbDown/Combat_ClimbDown_High" ),
		new Move( "slash_c", MoveKind.Strike, "Combat/Melee/Combat_Melee_Front_C" ) { Hits = new[] { 0.62f }, Bone = "tentacle13A_jnt", Radius = 0.5f, Damage = damage, Far = 2.2f, Rate = 1.25f },
		new Move( "slash_h", MoveKind.Strike, "Combat/Melee/Combat_Melee_Front_H" ) { Hits = new[] { 0.72f }, Bone = LeftHand, Radius = 0.5f, Damage = damage, Far = 2, Rate = 1.35f },
		new Move( "slash_e", MoveKind.Strike, "Combat/Melee/Combat_Melee_Front_E" ) { Hits = new[] { 0.82f }, Bone = LeftHand, Radius = 0.5f, Damage = damage, Near = 1.5f, Far = 3.5f, Weight = 0.6f, Rate = 1.25f },
		new Move( "leap_short", MoveKind.Leap, "Combat/JumpAttack/Combat_JumpAttack_Short_B" ) { Radius = 0.7f, Damage = damage, Near = 2.2f, Far = 5, Rest = 2.5f, Weight = 2, Push = 3 },
		new Move( "leap_long", MoveKind.Leap, "Combat/JumpAttack/Combat_JumpAttack_Long_B" ) { Radius = 0.7f, Damage = damage, Near = 5, Far = 11, Rest = 5, Push = 4 },
		// Off a wall, and from one
		new Move( "wall", MoveKind.Wall, "Combat/JumpWall/Combat_JumpWall_In_MediumLong" ) { Near = 2.5f, Far = 10, Rest = 6, Weight = 3, Rate = 1.25f },
		Onto( "wall_medium_short", "In_MediumShort" ), Onto( "wall_high_long", "In_HighLong" ), Onto( "wall_high_short", "In_HighShort" ), Onto( "wall_low_long", "In_LowLong" ), Onto( "wall_low_short", "In_LowShort" ),
		Onto( "off_medium_long", "Out_MediumLong" ), Onto( "off_medium_short", "Out_MediumShort" ), Onto( "off_high_long", "Out_HighLong" ), Onto( "off_high_short", "Out_HighShort" ), Onto( "off_low_long", "Out_LowLong" ), Onto( "off_low_short", "Out_LowShort" ),
		Onto( "cling", "Idle_A" ),
		new Move( "leap_wall", MoveKind.Leap, "Combat/JumpAttack/Combat_JumpAttack_Long_B" ) { Radius = 0.7f, Damage = damage, Far = 12, Weight = 0, Push = 4 },
		// Out of what it passed itself off as
		new Move( "pounce", MoveKind.Leap, "Combat/UnMimic/Combat_UnMimic_Attack_Short" ) { Radius = 0.7f, Damage = damage, Far = 6, Weight = 0, Push = 3, Rate = 1.7f },
		Slip( "step_left", "SideStep/Combat_SideStep_Left_A", 1.25f ), Slip( "step_left_b", "SideStep/Combat_SideStep_Left_B", 1.2f ), Slip( "step_right", "SideStep/Combat_SideStep_Right_B", 1.2f ),
		Slip( "step_right_b", "SideStep/Combat_SideStep_Right_A", 1.2f ), Slip( "step_back", "SideStep/Combat_SideStep_Back_A", 1.3f ),
		Slip( "dodge_back", "Dodge/Combat_Dodge_Back_A", 1.25f ), Slip( "dodge_back_b", "Dodge/Combat_Dodge_Back_B", 1.25f ), Slip( "dodge_left", "Dodge/Combat_Dodge_Left_A", 1.25f ),
		new Move( "hop", MoveKind.Show, "Combat/Leap/Combat_Leap_Forward_Medium" ) { Weight = 0, Rate = 1.1f },
		// As one of them does with Aaron Ingram in Psychotronics
		new Move( "feed", MoveKind.Feed, Scene + "Death_Mimic@262_372", Scene + "Death_Mimic@288_372" ) { Weight = 0, Far = 1.1f },
		// And then there are four, as in the Simulation Labs. The others come to be inside the first, one after another, and do as
		// it does until they tear apart. When they come, and when that is, are what the first of them hits at
		new Move( "split", MoveKind.Show, Parting + "1_Mimic@216_384" ) { Hits = new[] { 1.5f, 1.83f, 2.13f, 4.1f }, Weight = 0 },
		new Move( "split_1", MoveKind.Show, Parting + "2_Mimic@261_384" ) { Hits = new[] { 2.6f }, Weight = 0 },
		new Move( "split_2", MoveKind.Show, Parting + "3_Mimic@271_384" ) { Hits = new[] { 2.27f }, Weight = 0 },
		new Move( "split_3", MoveKind.Show, Parting + "4_Mimic@280_384" ) { Hits = new[] { 1.97f }, Weight = 0 },
	};

	static Move Taunt( string which ) => new( $"taunt_{which}", MoveKind.Show, $"Combat/CrazyIdle/Combat_CrazyIdle_{which.ToUpperInvariant()}" ) { Near = 5, Far = 20, Weight = 0.12f, Rate = 1.2f };
	static Move Onto( string name, string clip ) => new( name, MoveKind.Wall, $"Combat/JumpWall/Combat_JumpWall_{clip}" ) { Weight = 0, Far = 10, Rate = 1.25f };
	static Move Climb( string name, string clip ) => new( name, MoveKind.Climb, "Combat/" + clip ) { Weight = 0, Rate = 1.35f };

	/// <summary>It gathers itself, jumps at someone's head, and stays on it until it's torn off.</summary>
	static readonly Move[] Grab =
	{
		new Move( "grab", MoveKind.Show, "Combat/GrabPlayer/Combat_GrabPlayer_In" ) { Hits = new[] { 1.9f }, Near = 1.5f, Far = 7, Rest = 21, Weight = 5, Rate = 2.4f },
		new Move( "grab_leap", MoveKind.Leap, "Combat/GrabPlayer/Combat_GrabPlayer_Jump" ) { Radius = 0.6f, Far = 9, Weight = 0, Rate = 2.2f },
		new Move( "grab_hold", MoveKind.Hold, "Combat/GrabPlayer/Combat_GrabPlayer_Wrestling" ) { Weight = 0 },
		new Move( "grab_off", MoveKind.Show, "Combat/GrabPlayer/Combat_GrabPlayer_PlayerWin" ) { Weight = 0, Rate = 1.3f },
		new Move( "grab_miss", MoveKind.Show, "Combat/GrabPlayer/Combat_GrabPlayer_Abort" ) { Weight = 0 },
	};

	/// <summary>Out of the way, all at once. When, isn't left to chance alone.</summary>
	static Move Slip( string name, string clip, float rate ) => new( name, MoveKind.Aside, "Combat/" + clip ) { Weight = 0, Far = 15, Rest = 1.5f, Rate = rate };

	/// <summary>What all Phantoms do, and with what they shoot.</summary>
	static Move[] PhantomMoves( Move shot ) => new[]
	{
		new Move( "swipe_a", MoveKind.Strike, "Combat/Melee/Combat_Melee_Front_A" ) { Hits = new[] { 0.75f }, Bone = "r_middle19_jnt", Radius = 0.75f, Damage = 25, Far = 3, Push = 4 },
		new Move( "swipe_b", MoveKind.Strike, "Combat/Melee/Combat_Melee_Front_B" ) { Hits = new[] { 0.57f }, Bone = "l_middle19_jnt", Radius = 0.8f, Damage = 25, Far = 3, Push = 4 },
		new Move( "swipe_c", MoveKind.Strike, "Combat/Melee/Combat_Melee_Front_C" ) { Hits = new[] { 1.04f }, Bone = "r_middle19_jnt", Radius = 0.75f, Damage = 25, Near = 1.5f, Far = 4, Push = 4 },
		new Move( "swipe_d", MoveKind.Strike, "Combat/Melee/Combat_Melee_Front_D" ) { Hits = new[] { 1.15f }, Bone = "l_middle19_jnt", Radius = 0.75f, Damage = 25, Far = 3.5f, Push = 4 },
		new Move( "shift", MoveKind.Shift, "Combat/ShiftAttack/Combat_ShiftAttack_In", "Combat/ShiftAttack/Combat_ShiftAttack_Out" )
			{ Hits = new[] { 0.45f }, Bone = "r_middle19_jnt", Radius = 0.9f, Damage = 25, Near = 5, Far = 14, Rest = 7, Push = 5 },
		shot,
		new Move( "aside_left", MoveKind.Aside, "Combat/Shift/Combat_Shift_Left_In", "Combat/Shift/Combat_Shift_Left_Out" ) { Near = 3, Far = 25, Rest = 6, Weight = 0.5f },
		new Move( "aside_right", MoveKind.Aside, "Combat/Shift/Combat_Shift_Right_In", "Combat/Shift/Combat_Shift_Right_Out" ) { Near = 3, Far = 25, Rest = 6, Weight = 0.5f },
		// At someone who has got around it
		new Move( "side_left", MoveKind.Strike, "Combat/Melee/Combat_Melee_Left90_A" ) { Hits = new[] { 0.6f }, Bone = "r_middle19_jnt", Radius = 0.75f, Damage = 25, Far = 3, Push = 4, Side = 90 },
		new Move( "side_right", MoveKind.Strike, "Combat/Melee/Combat_Melee_Right90_A" ) { Hits = new[] { 0.65f }, Bone = "r_middle19_jnt", Radius = 0.75f, Damage = 25, Far = 3, Push = 4, Side = -90 },
		Vanish( "vanish_left", "Left_In", "Left_Out" ), Vanish( "vanish_right", "Right_In", "Right_Out" ), Vanish( "vanish_back", "Backward_In", "Forward_Out" ), Vanish( "vanish_ahead", "Forward_In", "Forward_Out" ),
		new Move( "lurk_a", MoveKind.Show, "Combat/Lurk/Combat_Lurk" ) { Weight = 0 }, new Move( "lurk_b", MoveKind.Show, "Combat/Lurk/Combat_Lurk_B" ) { Weight = 0 },
		new Move( "lurk_out", MoveKind.Show, "Combat/Lurk/Combat_Lurk_Out" ) { Weight = 0 },
		new Move( "lurk_strike", MoveKind.Strike, "Combat/Lurk/Combat_Lurk_Attack_A" ) { Hits = new[] { 0.3f }, Bone = "r_middle19_jnt", Radius = 0.75f, Damage = 25, Far = 3.5f, Weight = 0, Push = 5 },
	};

	static Move Vanish( string name, string begins, string ends ) => new( name, MoveKind.Escape, $"Combat/Shift/Combat_Shift_{begins}", $"Combat/Shift/Combat_Shift_{ends}" ) { Weight = 0, Far = 20 };

	/// <summary>Whatever it's full of, the Mimics around it are as well after this.</summary>
	static readonly Move Call = new( "call", MoveKind.Call, "Combat/CallMimic/Combat_CallMimic_Start", "Combat/CallMimic/Combat_CallMimic_Loop", "Combat/CallMimic/Combat_CallMimic_Loop", "Combat/CallMimic/Combat_CallMimic_Stop" )
		{ Hits = new[] { 0.05f }, Near = 4, Far = 30, Rest = 25, Weight = 12 };

	static readonly Control[] MimicControls = { Control.Left( "claw", "slash_c", "slash_h" ), Control.Right( "leap at someone", "leap_short", "leap_long" ), Control.F( "dart aside", "step_left", "step_right" ), Control.Two( "drain a body, and be four", "feed" ) };
	static readonly Control[] PhantomControls =
	{
		Control.Left( "claw", "swipe_a", "swipe_b", "swipe_d", "swipe_c" ), Control.Right( "psychic blast", "psiblast" ), Control.R( "shift up to someone and strike", "shift" ),
		Control.F( "shift the way you're going", "aside_left", "aside_right" ),
	};

	static Move Psiblast( ShotLook look, float damage, float speed, float turn, float blast ) => new( "psiblast", MoveKind.Shoot, "Combat/Psiblast/Combat_Psiblast_A" )
	{
		Hits = new[] { 0.99f }, Bone = "head_jnt", Damage = damage, Near = 4, Far = 28, Rest = 3.5f, Weight = 1.5f,
		Shot = look, ShotSpeed = speed, ShotTurn = turn, ShotBlast = blast, Push = 5,
	};

	static readonly Move Kinetic = Psiblast( ShotLook.Kinetic, 25, 22, 20, 1.75f );

	public static readonly TyphonKind[] All =
	{
		new( "mimic", "Mimic", Rig.Mimic, "mimic/mimic", 30 )
		{
			Radius = 0.3f, Height = 0.65f, Mass = 25, WalkSpeed = 2.25f, RunSpeed = 10, Sprints = 1.25f, Turn = 18, Distance = 1.4f, Moves = MimicMoves( 10 ), Controls = MimicControls, Mimics = true, Darts = true,
		},
		new( "mimicelite", "Greater Mimic", Rig.Mimic, "mimic/mimicelite", 85 )
		{
			Radius = 0.3f, Height = 0.7f, Mass = 35, WalkSpeed = 2.25f, RunSpeed = 10.5f, Sprints = 1.25f, Turn = 18, Distance = 1.4f, Moves = MimicMoves( 24 ).Concat( Grab ).ToArray(), Controls = MimicControls, Mimics = true, Darts = true,
		},
		new( "phantom", "Phantom", Rig.Phantom, "phantom/phantom", 100 ) { RunSpeed = 4.2f, Sprints = 1.8f, Lurks = true, Controls = PhantomControls, Moves = PhantomMoves( Kinetic ) },
		new( "phantomthermal", "Thermal Phantom", Rig.Phantom, "phantom/phantomthermal", 250 )
		{
			RunSpeed = 4.2f, Sprints = 1.8f, Aura = Aura.Fire,
			Controls = new[] { Control.Left( "claw", "swipe_a", "swipe_b", "swipe_d", "swipe_c" ), Control.Right( "burst of fire where you look", "thermogenesis" ), Control.R( "shift up to someone and strike", "shift" ), Control.F( "shift the way you're going", "aside_left", "aside_right" ), Control.Two( "set the Mimics around you on fire", "call" ) },
			Moves = PhantomMoves( new Move( "thermogenesis", MoveKind.Blast, "Combat/Psiblast/Combat_Psiblast_A" )
				{ Hits = new[] { 1.6f }, Damage = 60, Radius = 3.5f, Near = 0, Far = 14, Rest = 8, Weight = 1.2f, Push = 3 } ).Append( Call ).ToArray(),
		},
		new( "phantomvoltaic", "Voltaic Phantom", Rig.Phantom, "phantom/phantomvoltaic", 300 )
		{
			RunSpeed = 4.2f, Sprints = 1.8f, Aura = Aura.Electric, Controls = PhantomControls.Append( Control.Two( "electrify the Mimics around you", "call" ) ).ToArray(),
			Moves = PhantomMoves( Psiblast( ShotLook.Electric, 30, 20, 25, 1.25f ) ).Append( Call ).ToArray(),
		},
		new( "phantometheric", "Etheric Phantom", Rig.Phantom, "phantom/phantometheric", 200 )
		{
			RunSpeed = 4.2f, Sprints = 1.8f, Aura = Aura.Ether, Lurks = true,
			Controls = new[] { Control.Left( "claw", "swipe_a", "swipe_b", "swipe_d", "swipe_c" ), Control.Right( "psychic blast", "psiblast" ), Control.R( "shift up to someone and strike", "shift" ), Control.F( "part into two", "double" ) },
			Moves = PhantomMoves( Kinetic ).Append( new Move( "double", MoveKind.Double, "Combat/Shift/Combat_Shift_Left_In", "Combat/Shift/Combat_Shift_Left_Out" ) { Near = 2, Far = 25, Rest = 18, Weight = 4 } ).ToArray(),
		},
		new( "nightmare", "Nightmare", Rig.Nightmare, "nightmare/nightmare", 650 )
		{
			Controls = new[]
			{
				Control.Left( "claw", "claw_a", "claw_b", "low_a", "low_b" ), Control.Right( "three psychic blasts", "volley", "low_volley" ),
				Control.R( "lunge", "lunge_medium", "lunge_long", "low_medium", "low_long" ), Control.F( "stomp", "stomp" ), Control.Two( "strike fear into everyone around", "fear", "low_fear" ),
			},
			// It's too heavy for that
			Jump = 0, Radius = 1.1f, Height = 6.5f, Mass = 1500, WalkSpeed = 4.7f, RunSpeed = 9, Turn = 5, Distance = 3.5f,
			Moves = new[]
			{
				new Move( "claw_a", MoveKind.Strike, "Combat/Melee/Combat_Melee_Front_Short_A" ) { Hits = new[] { 0.42f }, Bone = "l_middle4_jnt", Radius = 1.5f, Damage = 75, Far = 5, Push = 9 },
				new Move( "claw_b", MoveKind.Strike, "Combat/Melee/Combat_Melee_Front_Short_B" ) { Hits = new[] { 0.36f }, Bone = "r_middle4_jnt", Radius = 1.5f, Damage = 75, Far = 5, Push = 9 },
				new Move( "lunge_medium", MoveKind.Strike, "Combat/Melee/Combat_Melee_Front_Medium_A" ) { Hits = new[] { 0.27f, 0.65f }, Bone = "l_middle4_jnt", Radius = 1.5f, Damage = 40, Near = 4, Far = 9, Rest = 3, Push = 6 },
				new Move( "lunge_long", MoveKind.Strike, "Combat/Melee/Combat_Melee_Front_Long_A" ) { Hits = new[] { 0.33f, 0.74f }, Bone = "r_middle4_jnt", Radius = 1.5f, Damage = 40, Near = 5, Far = 10, Rest = 3, Push = 6 },
				new Move( "stomp", MoveKind.Strike, "Combat/Stomp/Combat_Stomp_A" ) { Hits = new[] { 0.48f }, Bone = "l_foot_jnt", Radius = 4, Damage = 40, Far = 3.5f, Rest = 5, Push = 8 },
				new Move( "volley", MoveKind.Shoot, "Combat/PsiAttack/Combat_PsiAttack_A" )
					{ Hits = new[] { 1.25f, 1.67f, 2.09f }, Bone = "spine3_jnt", Damage = 40, Near = 8, Far = 40, Rest = 8, Weight = 1.5f, ShotSpeed = 14, ShotTurn = 35, ShotBlast = 3, Push = 6 },
				new Move( "fear", MoveKind.Fear, "Combat/Fear/Combat_Fear" ) { Hits = new[] { 0.47f }, Damage = 5, Radius = 6, Near = 1, Far = 7, Rest = 18, Weight = 1.5f },
				// At someone who has got around it
				new Move( "side_left", MoveKind.Strike, "Combat/Melee/Combat_Melee_Left_Medium_A" ) { Hits = new[] { 0.41f }, Bone = "r_middle4_jnt", Radius = 1.5f, Damage = 60, Far = 6, Push = 9, Side = 90 },
				new Move( "side_right", MoveKind.Strike, "Combat/Melee/Combat_Melee_Right_Medium_A" ) { Hits = new[] { 0.48f }, Bone = "l_middle4_jnt", Radius = 1.5f, Damage = 60, Far = 6, Push = 9, Side = -90 },
				// The same from under a ceiling
				new Move( "low_a", MoveKind.Strike, "Crouch/Melee/Crouch_Melee_Front_Short_A" ) { Hits = new[] { 0.47f }, Bone = "l_middle4_jnt", Radius = 1.4f, Damage = 75, Far = 4.5f, Push = 8 },
				new Move( "low_b", MoveKind.Strike, "Crouch/Melee/Crouch_Melee_Front_Short_B" ) { Hits = new[] { 0.43f }, Bone = "r_middle4_jnt", Radius = 1.4f, Damage = 75, Far = 4.5f, Push = 8 },
				new Move( "low_medium", MoveKind.Strike, "Crouch/Melee/Crouch_Melee_Front_Medium_A" ) { Hits = new[] { 0.3f }, Bone = "l_middle4_jnt", Radius = 1.4f, Damage = 40, Near = 4, Far = 7, Rest = 3, Push = 6 },
				new Move( "low_long", MoveKind.Strike, "Crouch/Melee/Crouch_Melee_Front_Long_A" ) { Hits = new[] { 0.33f }, Bone = "r_middle4_jnt", Radius = 1.4f, Damage = 40, Near = 5, Far = 8, Rest = 3, Push = 6 },
				new Move( "low_fear", MoveKind.Fear, "Crouch/Fear/Crouch_Fear" ) { Hits = new[] { 0.47f }, Damage = 5, Radius = 6, Near = 1, Far = 7, Rest = 18, Weight = 1.5f },
				new Move( "low_volley", MoveKind.Shoot, "Crouch/PsiAttack/Crouch_PsiAttack_A" )
					{ Hits = new[] { 1.25f, 1.67f, 2.09f }, Bone = "spine3_jnt", Damage = 40, Near = 6, Far = 40, Rest = 8, Weight = 1.5f, ShotSpeed = 14, ShotTurn = 35, ShotBlast = 3, Push = 6 },
			},
		},
		new( "poltergeist", "Poltergeist", Rig.Poltergeist, "poltergeist/poltergeist", 130 )
		{
			Radius = 0.35f, Height = 1.3f, Mass = 50, WalkSpeed = 2.05f, RunSpeed = 3, Distance = 8, Sprints = 2, Unseen = true,
			Controls = new[] { Control.Left( "throw something that's lying about", "throw" ), Control.Right( "toss someone into the air", "lift" ) },
			Moves = new[]
			{
				new Move( "throw", MoveKind.Throw, "Combat/Throw/Combat_Throw_Front" ) { Hits = new[] { 0.7f }, Damage = 30, Near = 1, Far = 22, Rest = 2.5f, Weight = 3 },
				new Move( "lift", MoveKind.Lift, "Combat/Lift/Combat_Lift_A" ) { Hits = new[] { 0.9f }, Damage = 5, Near = 0, Far = 14, Rest = 6, Push = 9 },
			},
		},
		new( "weaver", "Weaver", Rig.Weaver, "weaver/weaver", 160 )
		{
			Gait = Gait.Hover, Radius = 0.6f, Height = 2.6f, Mass = 90, WalkSpeed = 1.2f, RunSpeed = 3, Turn = 3, Hover = 0.8f, Lift = 0.7f, Distance = 9, Shield = true,
			Controls = new[] { Control.Left( "send out a swarm of cystoids", "create_cystoid" ), Control.Right( "raise a Phantom from a body", "create_phantom" ) },
			Moves = new[]
			{
				new Move( "create_cystoid", MoveKind.Spawn, "Create_Cystoid/Create_Cystoid" ) { Hits = Enumerable.Range( 0, 12 ).Select( x => 0.85f + x * 0.13f ).ToArray(), Bone = "cog_jnt", Near = 0, Far = 40, Rest = 12, Weight = 2 },
				new Move( "create_phantom", MoveKind.Raise, "Create_Phantom/Create_Phantom" ) { Hits = new[] { 1.9f }, Bone = "cog_jnt", Far = 2.5f, Rest = 14 },
			},
		},
		new( "telepath", "Telepath", Rig.Telepath, "telepath/telepath", 500 )
		{
			Gait = Gait.Hover, Radius = 0.9f, Height = 3, Mass = 300, WalkSpeed = 1.5f, RunSpeed = 3.5f, Turn = 3, Hover = 0.8f, Lift = 1.5f, Distance = 10,
			Controls = new[]
			{
				Control.Left( "psychic blast", "psychic_shot" ), Control.Right( "push everyone away", "repel" ),
				Control.R( "take over someone's mind", "mind_control" ), Control.F( "Psychoshock: five seconds, then it hurts all who see you", "psychoshock" ),
			},
			Moves = new[]
			{
				new Move( "psychic_shot", MoveKind.Shoot, "Relaxed/Idle/Relaxed_Idle_A_Empty" )
					{ Hits = new[] { 0.6f }, Bone = "spine02_jnt", Damage = 15, Near = 3, Far = 40, Rest = 2.2f, Shot = ShotLook.Psychic, ShotSpeed = 9, ShotTurn = 40, ShotBlast = 2.4f, Push = 2 },
				new Move( "repel", MoveKind.Blast, "Combat/Detect/Combat_Detect_Player" ) { Hits = new[] { 0.45f }, Damage = 15, Radius = 5, Far = 3.5f, Rest = 6, Weight = 4, Push = 11 },
				new Move( "mind_control", MoveKind.Control, "Combat/Detect/Combat_Detect_Player", "Relaxed/Idle/Relaxed_Idle_A_Empty" )
					{ Hits = new[] { 1.05f }, Bone = "spine02_jnt", Near = 2, Far = 26, Rest = 9, Shot = ShotLook.Psychic, ShotSpeed = 20, ShotTurn = 120, ShotBlast = 0.5f },
				new Move( "psychoshock", MoveKind.Shock, "Combat/Detect/Combat_Detect_Player", "Relaxed/Idle/Relaxed_Idle_A_Empty", "Relaxed/Idle/Relaxed_Idle_A_Empty", "Relaxed/Idle/Relaxed_Idle_A_Empty" )
					{ Hits = new[] { 0.2f }, Bone = "spine02_jnt", Damage = 60, Radius = 16, Near = 0, Far = 13, Rest = 28, Weight = 0.6f, Push = 5, Shot = ShotLook.Psychic },
			},
		},
		new( "technopath", "Technopath", Rig.Telepath, "technopath/technopath", 500 )
		{
			Gait = Gait.Hover, Radius = 0.9f, Height = 3, Mass = 400, WalkSpeed = 1.5f, RunSpeed = 3.5f, Turn = 3, Hover = 0.8f, Lift = 1.5f, Distance = 10, Aura = Aura.Electric, Machines = true,
			Controls = new[] { Control.Left( "electric blast", "electric_shot" ), Control.Right( "push everyone away", "repel" ), Control.R( "take over a machine", "machine_control" ) },
			Moves = new[]
			{
				new Move( "electric_shot", MoveKind.Shoot, "Relaxed/Idle/Relaxed_Idle_A_Empty" )
					{ Hits = new[] { 1.68f }, Bone = "spine02_jnt", Damage = 15, Near = 3, Far = 40, Rest = 1.5f, Shot = ShotLook.Electric, ShotSpeed = 20, ShotTurn = 25, ShotBlast = 2, Push = 2 },
				new Move( "machine_control", MoveKind.Control, "Combat/Detect/Combat_Detect_Player", "Relaxed/Idle/Relaxed_Idle_A_Empty" )
					{ Hits = new[] { 1.05f }, Bone = "spine02_jnt", Near = 0, Far = 40, Rest = 4, Shot = ShotLook.Electric, ShotSpeed = 20, ShotTurn = 120, ShotBlast = 0.5f },
				new Move( "repel", MoveKind.Blast, "Combat/Detect/Combat_Detect_Player" ) { Hits = new[] { 0.45f }, Damage = 15, Radius = 5, Far = 3.5f, Rest = 6, Weight = 4, Push = 11 },
			},
		},
		new( "cystoid", "Cystoid", Rig.Cystoid, "cystoid/cystoid", 10 )
		{
			Gait = Gait.Hover, Radius = 0.18f, Height = 0.4f, Mass = 5, WalkSpeed = 1.5f, RunSpeed = 3.5f, Turn = 8, Hover = 0.9f, Lift = 0.2f, Distance = 0.6f, Bursts = true, Suicidal = true,
			Moves = new[] { new Move( "burst", MoveKind.Blast ) { Damage = 11, Radius = 2.2f, Far = 1.4f, Push = 2 } },
		},
		Nest( "cystoidnest", "Cystoid Nest", Rig.Nest, "floor", Clings.Floor, 4 ),
		Nest( "cystoidnestwall", "Cystoid Nest (wall)", Rig.NestWall, "wall", Clings.Wall, 5 ),
		Nest( "cystoidnestceiling", "Cystoid Nest (ceiling)", Rig.NestCeiling, "ceiling", Clings.Ceiling, 6 ),
		Tentacle( "apextentacle", "Apex Tentacle", 1, 1000, 50 ),
		Tentacle( "apextentaclelarge", "Large Apex Tentacle", 1.5f, 1800, 70 ),
		Tentacle( "apextentaclehuge", "Huge Apex Tentacle", 3, 4000, 100 ),
	};

	/// <summary>It waits for someone to come near, and then bursts and lets out what it's full of.</summary>
	static TyphonKind Nest( string id, string title, Rig rig, string where, Clings on, int swarm ) => new( id, title, rig, $"cystoidnest/cystoidnest_{where}", 50 )
	{
		Gait = Gait.Still, Radius = 0.45f, Height = on == Clings.Floor ? 1.4f : 2, Lift = on == Clings.Floor ? 0 : 2, Mass = 200, Bursts = true, Swarm = swarm, Clings = on,
		Lit = $"Objects/characters/Aliens/CystoidNest/CystoidNest_{where}01_primed.mtl",
		Moves = new[]
		{
			new Move( "release", MoveKind.Spawn, rig.Idle ) { Hits = new[] { 0.6f }, Far = 14, Rest = 5, Rate = 2, Weight = 0 },
			new Move( "open", MoveKind.Open, rig.Idle ) { Hits = new[] { 0.1f }, Weight = 0 },
		},
	};

	/// <summary>The game's come in three sizes, the larger ones of the same make.</summary>
	static TyphonKind Tentacle( string id, string title, float size, float health, float damage ) => new( id, title, Rig.ApexTentacle, "apextentacle/apextentacle_0_8x50", health )
	{
		Gait = Gait.Still, Radius = 1.2f * size, Height = 9 * size, Mass = 20000, Turn = 1.5f / MathF.Sqrt( size ), Bursts = true, Scale = size, Like = "apextentacle",
		Moves = new[] { new Move( "slam", MoveKind.Strike, TentacleBend.Slam ) { Hits = new[] { TentacleBend.SlamAt }, Bone = TentacleBend.Tip, Radius = 2.2f * size, Damage = damage, Near = 0, Far = 15 * size, Rest = 3, Push = 9, Rate = 1 / MathF.Sqrt( size ) } },
	};
}
