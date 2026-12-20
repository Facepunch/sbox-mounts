using System.Collections.Generic;
using System.Linq;
using Mgs2Tanker.Formats;
using Sandbox;

namespace Mgs2Tanker;

/// <summary>
/// Walks a soldier along his patrol route (<see cref="Formats.Patrol"/>), playing his walk while he moves and his stand
/// while he waits. He doesn't see, hear or react, and goes straight from point to point as the route lays out.
/// The route is kept in saved properties (MGS2 space, mm): the scene the mount builds is copied before it runs, and
/// only those survive the copy.
/// </summary>
public sealed class Mgs2SoldierPatrol : Component
{
	[Property] public List<Vector3> Points { get; set; } = new();
	[Property] public List<int> Waits { get; set; } = new();
	[Property] public List<int> Facings { get; set; } = new();
	[Property] public Vector3 StartFeet { get; set; }
	[Property] public float StartYaw { get; set; }

	Patrol? _route;
	float _elapsed;
	string? _playing;

	internal void SetRoute( HzxRoute route, System.Numerics.Vector3 feet, float yaw )
	{
		Points = route.Points.Select( p => new Vector3( p.Position.X, p.Position.Y, p.Position.Z ) ).ToList();
		Waits = route.Points.Select( p => p.Wait ).ToList();
		Facings = route.Points.Select( p => p.Facing ).ToList();
		StartFeet = new Vector3( feet.X, feet.Y, feet.Z );
		StartYaw = yaw;
	}

	protected override void OnUpdate()
	{
		_route ??= Points.Count == 0 ? null : new Patrol(
			new HzxRoute( Points.Select( ( p, i ) => new HzxRoutePoint( new System.Numerics.Vector3( p.x, p.y, p.z ), default, 0,
				i < Waits.Count ? Waits[i] : 0, i < Facings.Count ? Facings[i] : 0 ) ).ToList() ),
			new System.Numerics.Vector3( StartFeet.x, StartFeet.y, StartFeet.z ), StartYaw );
		if ( _route is null ) return;
		_elapsed += Time.Delta;
		var s = _route.At( _elapsed );
		var at = Units.ToSbox( s.Feet );
		WorldPosition = new Vector3( at.X, at.Y, at.Z );
		WorldRotation = SoldierFacing( s.Yaw );
		var want = s.Walking ? SoldierModel.Walk : SoldierModel.Stand;
		if ( want != _playing && GetComponent<SkinnedModelRenderer>() is { } r )
		{
			r.Sequence.Name = want;
			_playing = want;
		}
	}

	/// <summary>A yaw (4096 a turn, 0 = MGS2 +z) as an s&amp;box rotation.</summary>
	internal static Rotation SoldierFacing( float yaw )
	{
		var q = Units.RotationToSbox( new System.Numerics.Vector3( 0, yaw, 0 ) );
		return new Rotation( q.X, q.Y, q.Z, q.W );
	}
}
