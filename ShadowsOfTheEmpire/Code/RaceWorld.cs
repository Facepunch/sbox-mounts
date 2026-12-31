using System;
using Sandbox;

namespace ShadowsOfTheEmpire;

internal static class RaceWorldQuery
{
	// 49EB60 -> 49E8D0 -> 49E840. Version 6, flag 4000h. The PC
	// linked list begins at 96. A tie retains the earlier record.
	internal static int Region( LevelData.RaceTile[] tiles, Vector3 point )
	{
		int result = -1;
		float best = float.PositiveInfinity;
		for ( int i = tiles.Length - 1; i >= 0; --i )
		{
			float d = (point - tiles[i].Matrix.Origin).LengthSquared;
			if ( d >= best ) continue;
			best = d;
			result = i;
		}
		return result;
	}

	// 49F723 and 49F743 both solve the same tag 3 node after 49EA10.
	static bool Solve( ref Vector3 point, LevelData.RaceTile tile, float radius )
	{
		var local = tile.Local( point );
		bool hit = SewerPhysics.Solve( tile.Faces, ref local, radius );
		hit |= SewerPhysics.Solve( tile.Faces, ref local, radius );
		point = tile.Matrix.Apply( local );
		return hit;
	}

	internal static bool Contact( LevelData.RaceTile[] tiles, ref Vector3 point, int region, float radius )
	{
		if ( (uint)region >= tiles.Length ) return false;
		var current = tiles[region];
		bool hit = Solve( ref point, current, radius );
		foreach ( int id in current.Links )
		{
			var next = tiles[id];
			var gap = next.Matrix.Origin - current.Matrix.Origin;
			float bound = .75f * Math.Max( Math.Abs( gap.x ), Math.Abs( gap.y ) );
			var d = point - next.Matrix.Origin;
			if ( Math.Abs( d.x ) - radius >= bound || Math.Abs( d.y ) - radius >= bound ) continue;
			hit |= Solve( ref point, next, radius );
		}
		return hit;
	}

	// 435527 passes the front probe first. 48B9C0 casts from its second
	// argument back to the first. 48BAA0 follows the tag 7 linked list.
	internal static bool Trace( LevelData.RaceTile[] tiles, Vector3 front, Vector3 previous, int region )
	{
		if ( (uint)region >= tiles.Length || (front - previous).Length <= .001f ) return false;
		var current = tiles[region];
		if ( Intersect( current, front, previous ) ) return true;
		foreach ( int id in current.Links )
			if ( Intersect( tiles[id], front, previous ) ) return true;
		return false;
	}

	static bool Intersect( LevelData.RaceTile tile, Vector3 front, Vector3 previous )
	{
		var a = tile.Local( previous );
		var delta = tile.Local( front ) - a;
		foreach ( var t in tile.Faces )
		{
			var ab = t.B - t.A;
			var ac = t.C - t.A;
			var p = Vector3.Cross( delta, ac );
			float det = ab.Dot( p );
			if ( det <= 0 ) continue;
			var d = a - t.A;
			float s = d.Dot( p );
			if ( s < 0 || s > det ) continue;
			var q = Vector3.Cross( d, ab );
			float u = delta.Dot( q );
			if ( u < 0 || s + u > det ) continue;
			float distance = ac.Dot( q );
			if ( distance > 0 && distance <= det ) return true;
		}
		return false;
	}

	// 4087F0 uses the interaction point rather than the visible origin.
	internal static bool Collectible( Vector3 d ) =>
		(double)d.x * d.x + (double)d.y * d.y < 3.2 * 3.2 && d.z >= -1.5 - 2.0 / 3 && d.z <= 1.5;
}

public sealed class RaceWorldPiece : Component
{
	[Property] public int Index { get; set; }
	internal ModelRenderer Renderer;
}

public sealed partial class RaceWorld : Component
{
	internal Action<int,bool> Pickup;
	public int RegionId { get; private set; }
	public int Taken { get; private set; }
	public float Spin { get; private set; }
	public float Frame { get; private set; } = 1;
	public bool Awake { get; private set; }
	internal void Restore( RaceMotion state )
	{
		RegionId = state.RegionId;
		Taken = state.Taken;
		Spin = state.Spin;
		Frame = state.Frame;
		Awake = state.Awake;
	}
	bool passed;
	float speed;
	int collected = -1;
	LevelData.RaceData data;
	RaceWorldPiece[] parts;
	LevelData.RaceData Bank => data ??= RaceLevel.RaceWorldData;

	// Signed executable table 6EFAC0. Duplicate ranks at the forks.
	internal static int Rank( int region ) => region switch
	{
		5 => 8, 6 => 9, 7 => 5, 8 => 6, 9 => 7, 13 => 19, 14 => 17,
		16 => 14, 17 => 13, 18 => 20, 19 => 18, 20 => 16, 25 => 26, 27 => 28,
		30 => 32, 31 => 33, 32 => 30, 33 => 31, 35 => 39, 36 => 38, 38 => 36,
		39 => 35, 40 => 41, 41 => 40, 42 => 44, 43 => 42, 44 => 43, 46 => 48,
		47 => 49, 48 => 50, 49 => 51, 50 => 46, 51 => 47, 52 => 54, 54 => 52,
		_ => region
	};

	internal Vector3 RegionCenter( int id ) => Bank.Tiles[id].Matrix.Origin;
	internal int Region( Vector3 pcPoint, int oldRegion ) => RaceWorldQuery.Region( Bank.Tiles, pcPoint );
	internal bool Contact( ref Vector3 pcPoint, int oldRegion, float radius ) =>
		RaceWorldQuery.Contact( Bank.Tiles, ref pcPoint, oldRegion, radius );
	internal bool Trace( Vector3 pcFrom, Vector3 pcTo, int region ) =>
		RaceWorldQuery.Trace( Bank.Tiles, pcFrom, pcTo, region );

	internal void Collect( Vector3 pcPoint, int region )
	{
		if ( !Networking.IsHost || Bank == null || (uint)region >= data.Tiles.Length ) return;
		foreach ( int id in data.Tiles[region].Links ) Scan( pcPoint, id );
		Scan( pcPoint, region );
	}

	void Scan( Vector3 position, int region )
	{
		foreach ( int id in data.Tiles[region].Tokens )
		{
			if ( (Taken & (1 << id)) != 0 ) continue;
			var token = data.Tokens[id];
			if ( !RaceWorldQuery.Collectible( token.Point - position ) ) continue;
			Taken |= 1 << id;
			Pickup?.Invoke( id, token.Life );
		}
	}

	internal void Advance( int region, float dt )
	{
		if ( !Networking.IsHost || Bank == null ) return;
		// 408230. Dfob +68 bit 1 is present for all thirteen.
		Spin += 180 * dt;
		if ( Spin > 360 ) Spin -= 360;
		if ( (uint)region >= data.Tiles.Length ) return;
		RegionId = region;
		if ( !passed && region is 24 or 26 )
		{
			Awake = true;
			passed = region == 26;
			speed = passed ? data.Dock.Rate : .0001f;
		}
		if ( region == 32 ) Awake = false;
		if ( Awake ) Frame = Math.Min( 181, Frame + speed * dt );
	}

	protected override void OnUpdate()
	{
		if ( Scene.IsEditor || Bank == null ) return;
		if ( RaceLevel.RaceWorldData != data ) { ReleaseWorld(); return; }
		if ( parts == null )
		{
			parts = new RaceWorldPiece[17];
			foreach ( var part in GameObject.GetComponentsInChildren<RaceWorldPiece>() )
			{
				if ( !part.IsValid() ) continue;
				parts[part.Index - 97] = part;
				part.Renderer = part.GetComponent<ModelRenderer>();
			}
		}
		// Course sectors stay resident and visible regardless of who leads.
		// The PC neighbor table still controls pickup and terrain queries.
		if ( collected != Taken )
		{
			for ( int i = 0; i < data.Tokens.Length; ++i )
				Show( i + 97, (Taken & (1 << i)) == 0 );
			collected = Taken;
		}
		foreach ( var token in data.Tokens )
		{
			var part = parts[token.Index];
			if ( part.IsValid() && part.Renderer.IsValid() && part.Renderer.Enabled )
				part.LocalRotation = Rotation.FromYaw( token.Heading + Spin );
		}
		AnimateDock();
	}

	void Show( int i, bool enabled )
	{
		var part = parts[i - 97];
		if ( part.IsValid() && part.Renderer.IsValid() && part.Renderer.Enabled != enabled ) part.Renderer.Enabled = enabled;
	}

	void ReleaseWorld()
	{
		ReleaseView();
		parts = null;
		data = null;
		collected = -1;
		Pickup = null;
	}
	protected override void OnDestroy() => ReleaseWorld();
}

// Independent map root. MapInstance owns creation and retirement. The ten
// slots refer to the locally built bikes, never to another peer's objects.
public sealed class RaceMotion : Component
{
	[Sync( SyncFlags.FromHost )] public int RegionId { get; private set; }
	[Sync( SyncFlags.FromHost )] public int Taken { get; private set; }
	[Sync( SyncFlags.FromHost )] public float Spin { get; private set; }
	[Sync( SyncFlags.FromHost )] public float Frame { get; private set; } = 1;
	[Sync( SyncFlags.FromHost )] public bool Awake { get; private set; }
	[Sync( SyncFlags.FromHost )] NetDictionary<int, Transform> Riders { get; set; } = new();
	[Sync( SyncFlags.FromHost )] NetDictionary<int, Vector3> Markers { get; set; } = new();
	[Sync( SyncFlags.FromHost )] Guid BikeId { get; set; }
	[Sync( SyncFlags.FromHost )] bool Flash { get; set; }
	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal void ContactSound( int id, float pitch, Vector3 at )
	{
		if ( !Networking.IsHost && race.IsValid() && race.Motion == this )
			race.Audio.Play( id, pitch, at );
	}

	RaceMission race;
	RaceWorld world;

	protected override void OnFixedUpdate()
	{
		if ( !race.IsValid() || !world.IsValid() )
		{
			var map = GetComponentInParent<MapInstance>();
			if ( !map.IsValid() || map.MapName != RaceLevel.RacePath ) return;
			race = map.GameObject.GetComponentInChildren<RaceMission>();
			if ( !race.IsValid() ) return;
			race.Motion = this;
			world = race.GetComponent<RaceWorld>();
			if ( !world.IsValid() ) return;
		}
		if ( Networking.IsHost )
		{
			RegionId = world.RegionId;
			Taken = world.Taken;
			Spin = world.Spin;
			Frame = world.Frame;
			Awake = world.Awake;
			BikeId = race.PublishStrip( Markers, out bool phase );
			Flash = phase;
		}
		else
		{
			world.Restore( this );
			race.RestoreStrip( Markers, Flash, BikeId );
		}

		for ( int i = 1; i < race.Bikes.Length; ++i )
		{
			var bike = race.Bikes[i];
			if ( !bike.IsValid() ) continue;
			bool visible = Riders.TryGetValue( i, out var pose );
			if ( Networking.IsHost )
			{
				if ( !bike.Enabled )
				{
					if ( visible ) Riders.Remove( i );
				}
				else if ( !visible || pose != bike.LocalTransform ) Riders[i] = bike.LocalTransform;
			}
			else
			{
				if ( visible && pose != bike.LocalTransform ) bike.LocalTransform = pose;
				if ( bike.Enabled != visible ) bike.Enabled = visible;
			}
		}
	}
}
