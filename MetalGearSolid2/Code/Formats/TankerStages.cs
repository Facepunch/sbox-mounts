using System;
using System.Collections.Generic;
using System.Linq;

namespace Mgs2Tanker.Formats;

/// <summary>The 15 Tanker-chapter stage ids and their human-readable area names.</summary>
public static class TankerStages
{
	public const string OpeningDeck = "w00a";
	public static bool InMapSelect( string stage ) => stage == OpeningDeck;

	public static IReadOnlyList<string> All { get; } = new[]
	{
		"w00a", "w00b", "w00c",
		"w01a", "w01b", "w01c", "w01d", "w01e", "w01f",
		"w02a",
		"w03a", "w03b",
		"w04a", "w04b", "w04c",
	};

	static readonly HashSet<string> Set = new( All, StringComparer.OrdinalIgnoreCase );

	public static bool IsTanker( string stageId ) => stageId is not null && Set.Contains( stageId );

	/// <summary>First stage whose id starts with a 3-char prefix like "w01", or null.</summary>
	public static string? FirstWithPrefix( string prefix ) =>
		All.FirstOrDefault( s => s.StartsWith( prefix, StringComparison.OrdinalIgnoreCase ) );

	public static string AreaName( string stageId ) => stageId.ToLowerInvariant() switch
	{
		"w00a" => "Aft Deck",
		"w00b" => "Navigational Deck – Port",
		"w00c" => "Navigational Deck – Starboard",
		"w01a" => "Deck A – Crew's Quarters",
		"w01b" => "Deck B – Crew's Quarters",
		"w01c" => "Deck C – Crew's Quarters",
		"w01d" => "Deck D – Galley",
		"w01e" => "Deck E – Bridge",
		"w01f" => "Deck A – Crew's Lounge",
		"w02a" => "Engine Room",
		"w03a" => "Deck 2 – Port",
		"w03b" => "Deck 2 – Starboard",
		"w04a" => "Hold 1",
		"w04b" => "Hold 2",
		"w04c" => "Hold 3",
		_ => "Unknown",
	};
}

/// <summary>Walkable positions on each side of a transition, in s&box inches and degrees.
/// Paired from the script starts and matching doorways. Deck variants share the same
/// geometry, so the two sides of the bridge lead to different aft deck scenes.</summary>
public readonly record struct Landing( string Stage, float X, float Y, float Z, float Yaw );
public readonly record struct Passage( Landing From, Landing To )
{
	// The lower aft doors sit at Y=199. The return spawn lies in the
	// through corridor, so only walking up to the panel should transfer.
	public bool AftDoor => (From.Stage, To.Stage) is ("w00a", "w01a") or ("w01a", "w00a");
	public float TriggerX => AftDoor ? MathF.CopySign( 346, From.X ) : From.X;
	public float TriggerY => AftDoor ? (From.Stage == "w01a" ? 207 : 191) : From.Y;
}
public static class TankerPassages
{
	public static IReadOnlyList<Passage> Pairs { get; } = new Passage[]
	{
		// The starboard door shares a frame at Y=433 on both versions of Deck A.
		new( new( "w01a", 425f, 400f, 6f, 270f ), new( "w01f", 425f, 467f, 6f, 90f ) ),
		new( new( "w01a", -412.1f, 416.2f, 6.0f, 270.0f ), new( "w01f", -443.7f, 412.6f, 6.0f, 67.5f ) ),
		new( new( "w01b", 398.0f, 464.0f, 124.0f, 101.0f ), new( "w01c", -415.0f, 578.0f, 242.2f, 292.5f ) ),
		new( new( "w01c", -24.0f, 604.0f, 242.1f, 270.0f ), new( "w01d", -17.0f, 684.3f, 360.3f, 270.0f ) ),
		new( new( "w01d", 59.0f, 550.0f, 360.3f, 22.5f ), new( "w01e", 59.0f, 551.0f, 478.4f, 90.0f ) ),
		new( new( "w02a", -659.0f, 1230.0f, -190.9f, 270.0f ), new( "w03a", -659.0f, 1325.0f, -190.9f, 90.0f ) ),
		new( new( "w03a", 411.0f, 4998.0f, -190.9f, 180.0f ), new( "w03b", 500.0f, 4998.0f, -190.9f, 0.0f ) ),
		// The door beside the battle corridor entrance faces the bow. The passage
		// into Hold 1 is the other transverse door, 57 m down the corridor.
		new( new( "w03b", 500.0f, 2756.0f, -190.9f, 0.0f ), new( "w04a", 432.0f, -88.0f, -190.9f, 180.0f ) ),
		new( new( "w00a", -367.0f, 150.0f, 6.0f, 202.5f ), new( "w01a", -367.0f, 246.0f, 6.0f, 0.0f ) ),
		new( new( "w00a", -515.0f, 384.0f, 124.1f, 270.0f ), new( "w01b", -367.0f, 404.0f, 124.0f, 90.0f ) ),
		new( new( "w01f", -120.0f, 351.0f, 124.0f, 0.0f ), new( "w01b", -178.0f, 409.0f, 124.0f, 112.5f ) ),
		new( new( "w01f", -445.0f, 443.0f, -190.9f, 90.0f ), new( "w02a", -405.0f, 433.0f, -190.9f, 67.5f ) ),
		new( new( "w00b", -254.0f, 640.0f, 478.4f, 247.5f ), new( "w01e", -202.0f, 657.0f, 478.4f, 0.0f ) ),
		new( new( "w04a", -315.0f, 927.0f, -663.1f, 0.0f ), new( "w04b", -315.0f, 20.0f, -663.3f, 90.0f ) ),
		new( new( "w04a", -433.0f, 929.0f, -348.3f, 270.0f ), new( "w04b", -433.0f, 20.0f, -348.3f, 90.0f ) ),
		new( new( "w04b", -315.0f, 927.0f, -663.1f, 0.0f ), new( "w04c", -315.0f, 20.0f, -662.9f, 90.0f ) ),
		new( new( "w04b", -433.0f, 929.0f, -348.3f, 270.0f ), new( "w04c", -433.0f, 20.0f, -348.3f, 90.0f ) ),
		new( new( "w00a", 367.0f, 150.0f, 6.0f, 337.5f ), new( "w01a", 367.0f, 246.0f, 6.0f, 180.0f ) ),
		new( new( "w00a", 515.0f, 384.0f, 124.1f, 270.0f ), new( "w01b", 384.0f, 384.0f, 124.0f, 90.0f ) ),
		new( new( "w01f", 120.0f, 351.0f, 124.0f, 180.0f ), new( "w01b", 178.0f, 409.0f, 124.0f, 67.5f ) ),
		new( new( "w01f", 445.0f, 443.0f, -190.9f, 90.0f ), new( "w02a", 405.0f, 433.0f, -190.9f, 112.5f ) ),
		new( new( "w00c", 254.0f, 640.0f, 478.4f, 0.0f ), new( "w01e", 202.0f, 657.0f, 478.4f, 180.0f ) ),
		new( new( "w04a", 315.0f, 927.0f, -663.3f, 180.0f ), new( "w04b", 315.0f, 20.0f, -663.3f, 90.0f ) ),
		new( new( "w04a", 433.0f, 929.0f, -348.3f, 270.0f ), new( "w04b", 433.0f, 20.0f, -348.3f, 90.0f ) ),
		new( new( "w04b", 315.0f, 927.0f, -663.1f, 180.0f ), new( "w04c", 315.0f, 20.0f, -662.9f, 90.0f ) ),
		new( new( "w04b", 433.0f, 929.0f, -348.3f, 270.0f ), new( "w04c", 433.0f, 20.0f, -348.3f, 90.0f ) ),
	};

	public static IEnumerable<Passage> From( string stage )
	{
		foreach ( var pair in Pairs )
		{
			if ( pair.From.Stage == stage ) yield return pair;
			if ( pair.To.Stage == stage ) yield return new Passage( pair.To, pair.From );
		}
	}
}

/// <summary>Each arrival shares a point with its return passage. Leave the
/// landing before re-entering it, with a margin for controller jitter.</summary>
public sealed class TankerApproach
{
	bool _clear;

	public bool Enter( float distance, float elevation, bool atDoor = true )
	{
		if ( distance >= 52 || MathF.Abs( elevation ) > 48 ) _clear = true;
		if ( !_clear || !atDoor || distance > 40 || MathF.Abs( elevation ) > 34 ) return false;
		_clear = false;
		return true;
	}
}
