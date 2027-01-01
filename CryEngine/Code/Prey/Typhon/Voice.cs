using System;
using System.Collections.Generic;

namespace Prey;

/// <summary>What a Typhon is up to, as far as it can be heard.</summary>
public enum TyphonMood { Idle, Search, Combat }

/// <summary>Something heard during a move: when, in seconds from its beginning, or from its first hit when that's below zero.</summary>
internal sealed record MoveSound( string Move, float At, string Sound )
{
	public const float Hit = -1;
}

/// <summary>What a kind of Typhon sounds like, by the game's own names for that. Its animations have more of their own.</summary>
internal sealed record Voice( params string[] Living )
{
	/// <summary>As it's hurt, and as it dies.</summary>
	public string Hurt { get; init; }
	public string[] Dying { get; init; } = Array.Empty<string>();

	/// <summary>What the body it leaves gives off.</summary>
	public string Body { get; init; }

	/// <summary>A sound that it would make otherwise, but had better not.</summary>
	public uint Without { get; init; }

	/// <summary>Whose words it has, for those that say something.</summary>
	public string Speaks { get; init; }

	public string Step { get; init; }

	/// <summary>Every so many seconds while it gets about, and while it does nothing much.</summary>
	public string Moving { get; init; }
	public string Restless { get; init; }
	public float Every { get; init; } = 4;

	/// <summary>As it sees someone, and as its mood changes.</summary>
	public string[] Notice { get; init; } = Array.Empty<string>();
	public string[] Idle { get; init; } = Array.Empty<string>();
	public string[] Search { get; init; } = Array.Empty<string>();
	public string[] Combat { get; init; } = Array.Empty<string>();

	/// <summary>What goes on for as long as it's after someone.</summary>
	public string Chasing { get; init; }

	public MoveSound[] Moves { get; init; } = Array.Empty<MoveSound>();

	static readonly Voice mimic = new( "Play_Mimic_Living_LP" )
	{
		Hurt = "Play_Mimic_Vox_Pain", Dying = new[] { "Play_Mimic_Death_Hit" }, Body = "Play_Phantom_Death_Static", Step = "Play_Mimic_Step", Restless = "Play_Mimic_Glitch", Every = 6,
	};

	static Voice Phantom( string living ) => new( living )
	{
		Speaks = "phantom", Hurt = "Play_Phantom_Vox_Pain", Dying = new[] { "Play_Phantom_DeathStinger" }, Body = "Play_Phantom_Death_Static", Step = "Play_Phantom_Steps",
		Notice = new[] { "Play_Phantom_Vox_Enter_Notice" },
		Idle = new[] { "Play_Phantom_State_Idle", "Play_Phantom_Vox_Enter_Idle" },
		Search = new[] { "Play_Phantom_State_Search", "Play_Phantom_Vox_Enter_Search" },
		Combat = new[] { "Play_Phantom_State_Combat", "Play_Phantom_Vox_Enter_Combat" },
	};

	static readonly Dictionary<string, Voice> all = new()
	{
		["mimic"] = mimic,
		["mimicelite"] = mimic,
		// Without a crowd of voices that never stops, and drowns out the words it does say
		["phantom"] = Phantom( "Play_Phantom_Exist_LP" ) with { Without = 198529476 },
		["phantomthermal"] = Phantom( "Play_Phantom_Thermal_Exist_LP" ) with
		{
			Moves = new MoveSound[] { new( "thermogenesis", 0, "Play_Phantom_Thermal_Thermogenesis_Build_Body" ), new( "call", 0, "Play_Phantom_CallMimics" ), new( "call", 0.1f, "Play_Phantom_Vox_CallMimics_01" ) },
		},
		["phantomvoltaic"] = Phantom( "Play_Phantom_Voltaic_ElectricBody_LP" ) with { Restless = "Play_Phantom_Voltaic_BodySparks", Every = 5, Moves = new MoveSound[] { new( "call", 0, "Play_Phantom_CallMimics" ), new( "call", 0.1f, "Play_Phantom_Vox_CallMimics_01" ) } },
		["phantometheric"] = Phantom( "Play_Phantom_Etheric_LP" ) with
		{
			Dying = new[] { "Play_Phantom_DeathStinger_Etheric" }, Moves = new MoveSound[] { new( "double", 0, "Play_Phantom_Etheric_DirectionalBlast" ) },
		},
		["nightmare"] = new( "Play_Nightmare_Exist_LP" )
		{
			Hurt = "Play_Nightmare_Vox_Damage", Dying = new[] { "Play_Nightmare_Death" }, Step = "Play_Nightmare_mvmt_step",
			Notice = new[] { "Play_Nightmare_Announce_Stinger" }, Idle = new[] { "Play_Nightmare_State_Idle" }, Combat = new[] { "Play_Nightmare_State_Combat" },
		},
		["poltergeist"] = new( "Play_Poltergeist_Exist_LP" )
		{
			Speaks = "poltergeist", Hurt = "Play_Poltergeist_Vox_Pain", Dying = new[] { "Play_Poltergeist_Death", "Play_Phantom_Vox_Death" }, Body = "Play_Phantom_Death_Static", Step = "Play_Poltergeist_Walk",
			Moves = new MoveSound[] { new( "lift", 0, "Play_Poltergeist_Lift" ), new( "lift", MoveSound.Hit, "Play_Poltergeist_Lift_End" ) },
		},
		["weaver"] = new( "Play_Weaver_Exist_LP" )
		{
			Hurt = "Play_Weaver_Vox_Damage", Dying = new[] { "Play_Weaver_Vox_Death" }, Moving = "Play_Weaver_Movement_A", Restless = "Play_Weaver_Swish_Whispers", Every = 5,
			Notice = new[] { "Play_Weaver_Movement_B", "Play_Weaver_Alarm_Call" },
			Moves = new MoveSound[] { new( "create_phantom", 0, "Play_Weaver_Create_Phantom" ), new( "create_phantom", 0.1f, "Play_Weaver_Movement_A" ), new( "create_phantom", 1.5f, "Play_Weaver_Swish_Whispers" ) },
		},
		["telepath"] = new( "Play_Telepath_Exist_LP" )
		{
			Hurt = "Play_Telepath_Vox_Damage", Dying = new[] { "Play_Telepath_DeathStinger" }, Moving = "Play_Overseer_Turn",
			Notice = new[] { "Play_Telepath_Vox_Notice" }, Idle = new[] { "Play_Telepath_Vox_Idle_State" }, Combat = new[] { "Play_Telepath_Vox_Combat_State" },
			Moves = new MoveSound[]
			{
				new( "repel", 0, "Play_Telepath_Repel_Cast" ), new( "mind_control", 0, "Play_Telepath_Vox_Cast_Corruption" ), new( "psychoshock", 0, "Play_Telepath_Psychoshock_Build" ),
			},
		},
		["technopath"] = new( "Play_Technopath_Exist_LP" )
		{
			Hurt = "Play_Technopath_Vox_Damage", Dying = new[] { "Play_Technopath_Death" }, Moving = "Play_TechnoPath_Vox_Move", Every = 6,
			Notice = new[] { "Play_Technopath_Vox_NoticePlayer" }, Idle = new[] { "Set_Switch_Technopath_Idle" }, Combat = new[] { "Set_Switch_Technopath_Combat" },
			Moves = new MoveSound[] { new( "electric_shot", 0, "Play_Technopath_ElectricBlast_Build" ), new( "electric_shot", MoveSound.Hit, "Play_Technopath_ElectricBlast_Zap" ), new( "repel", 0, "Play_Technopath_Cast" ), new( "machine_control", 0, "Play_Technopath_ElectricBlast_Build" ), new( "machine_control", MoveSound.Hit, "Play_Technopath_Cast" ) },
		},
		["cystoid"] = new( "Play_Cystoid_Idle_Vox" ) { Notice = new[] { "Play_Cystoid_Proximity" }, Chasing = "Play_Cystoid_FollowPlayer" },
		["cystoidnest"] = new( "Play_CystoidNest_Exist" )
		{
			Notice = new[] { "Play_CystoidNest_Alert" }, Moves = new MoveSound[] { new( "release", MoveSound.Hit, "Play_Weaver_Excrete_Cystoid" ) },
		},
		["apextentacle"] = new( "Play_Apex_LP" ) { Notice = new[] { "Play_Apex_TargetChange" }, Moves = new MoveSound[] { new( "slam", 0, "Play_Apex_TargetChange" ) } },
	};

	public static Voice Of( TyphonKind kind ) => all.GetValueOrDefault( kind.Id ) ?? all.GetValueOrDefault( kind.Id.StartsWith( "cystoidnest" ) ? "cystoidnest" : kind.Look );
}
