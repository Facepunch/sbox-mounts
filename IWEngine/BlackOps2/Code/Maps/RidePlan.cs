using BlackOps2.Formats;

namespace BlackOps2;

enum RideKind { Lift, Pod, Gondola, Bus, Tank, Plane }

/// <summary>The way from one stop to the next: where it is every <see cref="Step"/> seconds.</summary>
sealed record RideLeg( Transform[] Frames, int To )
{
	public const float Step = 0.1f;
	public float Length => (Frames.Length - 1) * Step;

	public Transform At( float time )
	{
		float frame = Math.Clamp( time / Step, 0, Frames.Length - 1 );
		int first = Math.Min( (int)frame, Frames.Length - 2 );
		return Frames.Length == 1 ? Frames[0] : Transform.Lerp( Frames[first], Frames[first + 1], frame - first, true );
	}
}

/// <summary>A door that slides out of the way at one of the stops.</summary>
/// <param name="At">Where it is when it's shut, seen from the ride at its first stop.</param>
/// <param name="Stays">It belongs to the stop and doesn't come along.</param>
sealed record RideDoor( string Model, Transform At, Vector3 Open, int Stop, bool Stays );

/// <summary>Where someone can make it go.</summary>
/// <param name="Moves">It comes along, so its place is seen from the ride.</param>
/// <param name="Stop">It only works while the ride is there, or anywhere if it's below zero.</param>
sealed record RideCounter( Vector3 At, bool Moves, int Stop, int Cost, string Title );

/// <summary>Something that takes players from one place to another.</summary>
/// <param name="Legs">One for each stop, that starts there.</param>
/// <param name="Firsts">Where it can be when a game starts. All rides of a map take the same one of theirs.</param>
sealed record RidePlan( string Id, RideKind Kind, string Model, RideLeg[] Legs, int[] Firsts )
{
	public RideDoor[] Doors { get; init; } = [];
	public RideCounter[] Counters { get; init; } = [];
	/// <summary>What is in the way as long as its doors are shut.</summary>
	public (Transform At, ZoneBrush[] Blocks)[] Blockers { get; init; } = [];
	/// <summary>How far its front wheels are from the back ones, if it goes by road.</summary>
	public float Wheelbase { get; init; }
	/// <summary>How high above the ground the points of its road are.</summary>
	public float RoadHeight { get; init; }
	/// <summary>Where the map's makers had it.</summary>
	public Transform Home { get; init; }
}

/// <summary>A model that is on such a ride, with what its parts can do.</summary>
sealed record RideModel( ZoneBone[] Bones, ModelPiece[] Pieces, Dictionary<string, (Transform[][] Frames, float Rate)> Clips );
