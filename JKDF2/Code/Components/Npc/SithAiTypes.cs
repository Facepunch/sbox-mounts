using System;
using SithEngine.Sith;

namespace SithEngine;

/// <summary>Bitmask matching OpenJKDF2 SithAIMode (actor->flags).</summary>
[Flags]
public enum SithAiMode : uint
{
	None = 0,
	Moving = 0x0001,
	Attacking = 0x0002,
	Searching = 0x0004,
	Turning = 0x0008,
	HasDest = 0x0010,
	HasFireTarget = 0x0020,
	NoCheckForCliff = 0x0040,
	Active = 0x0200,
	TargetVisible = 0x0400,
	Fleeing = 0x0800,
	Sleeping = 0x1000,
	Disabled = 0x2000
}

/// <summary>Bitmask matching OpenJKDF2 SithAIEventType.</summary>
[Flags]
public enum SithAiEvent : uint
{
	None = 0,
	Damaged = 0x0001,
	Sound = 0x0002,
	Touched = 0x0004,
	ModeChanged = 0x0100,
	HitWall = 0x0200,
	HitCliff = 0x0400,
	GoalReached = 0x0800,
	Targeted = 0x1000
}

/// <summary>Sight-check result matching OpenJKDF2 sithAI_CheckSightThing return codes.</summary>
public enum SithSightStatus : byte
{
	Visible = 0,
	TooFar = 1,
	OutOfFov = 2,
	Occluded = 3
}

/// <summary>Per-instinct runtime state matching OpenJKDF2 SithAIInstinctState.</summary>
internal sealed class SithInstinctState
{
	public bool Disabled { get; set; }
	public float NextUpdate { get; set; }
	public float Param0 { get; set; }
	public float Param1 { get; set; }
	public float Param2 { get; set; }
	public float Param3 { get; set; }

	public void Reset( float now )
	{
		Disabled = false;
		NextUpdate = now;
		Param0 = 0f;
		Param1 = 0f;
		Param2 = 0f;
		Param3 = 0f;
	}
}

internal readonly struct SithAiEventData
{
	public GameObject SourceObject { get; init; }
	public SithAwarenessEntry? Awareness { get; init; }
	public SithAiMode OldModes { get; init; }
	public Vector3 Position { get; init; }
	public Vector3 Direction { get; init; }
}

internal interface ISithInstinct
{
	string Name { get; }
	SithAiMode UpdateModes { get; }
	SithAiMode UpdateBlockModes { get; }
	SithAiEvent TriggerEvents { get; }

	/// <summary>
	/// Executes a periodic poll (evt == None) or an event callback.
	/// Return true if modes/state transitioned and event scanning should stop / poll should restart.
	/// </summary>
	bool Execute( SithAiBrain brain, AiInstinctEntry entry, SithInstinctState state, SithAiEvent evt, in SithAiEventData data );
}
