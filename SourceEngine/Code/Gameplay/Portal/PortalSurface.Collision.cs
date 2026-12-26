using System;
using Sandbox.Physics;
using static Source1.Portals.PortalClip;

namespace Source1.Portals;

/// <summary>
/// An object travelling through a portal stops
/// colliding with the static world and collides with this instead: the world in front of the portal, the wall behind
/// it with a rectangular hole cut through, and the world in front of the linked portal brought round behind the wall.
/// </summary>
public sealed partial class PortalSurface
{
	/// <summary>Simulated by a portal: passes through the static world and collides with portal environments instead.</summary>
	public const string TravellerTag = "source1_portal_traveller";

	/// <summary>A portal's collision environment and shadow clones, solid only to what that portal simulates.</summary>
	public const string FrameTag = "source1_portal_frame";

	/// <summary>A simulated object's physics clone out of the linked portal: it pushes things there but ignores the world.</summary>
	public const string ShadowTag = "source1_portal_shadow";

	/// <summary>
	/// The map's static world: what a portal environment stands in for. Brush entities and props also carry "world",
	/// and since the least colliding of all tag pairs wins, ignoring "world" would let travellers through them too.
	/// </summary>
	public const string StaticWorldTag = "source1_portal_static_world";

	const float HoleHalfWidth = HalfWidth + 0.1f, HoleHalfHeight = HalfHeight + 0.1f;
	const float WallMinThickness = 0.1f;
	const float WallTubeDepth = 1f, WallTubeOffset = 0.01f;
	const float WallFarDist = 200f;
	const float WorldWallSeparation = 0.1f;
	// sv_portal_collision_sim_bounds_x/y/z: how much of the world in front of a portal is simulated.
	const float SimForward = 200, SimAcross = 200, SimUp = 252;

	GameObject _localEnvironment, _remoteEnvironment;
	PortalSurface _remoteBuiltFor;
	Transform _remoteBuiltAt;

	static void InstallCollisionRules( Scene scene )
	{
		var world = scene.PhysicsWorld;
		if ( world?.CollisionRules is { } rules && rules is not Rules
			&& rules.Pairs.GetValueOrDefault( (TravellerTag, StaticWorldTag) ) != CollisionRules.Result.Ignore )
			world.CollisionRules = new Rules( rules, scene );
		TagStaticWorld( scene );
	}

	/// <summary>Marks the map's static colliders for clipping.</summary>
	static void TagStaticWorld( Scene scene )
	{
		foreach ( var collider in scene.GetAllComponents<Collider>() )
		{
			if ( collider.Rigidbody.IsValid() || collider.IsTrigger || !collider.Static ) continue;
			var go = collider.GameObject;
			if ( go.Tags.Has( StaticWorldTag ) || !go.Tags.Has( "world" ) ) continue;
			if ( PortalWorldGeometry.ExcludedTags.Any( go.Tags.Has ) ) continue;
			go.Tags.Add( StaticWorldTag );
		}
	}

	sealed class Rules : CollisionRules
	{
		public Rules( CollisionRules original, Scene scene )
		{
			Defaults = new( original.Defaults );
			Pairs = new( original.Pairs );
			Defaults[FrameTag] = Result.Ignore;
			// Controller sweeps combine every tag on the player. A default Ignore on any one
			// of them would exclude the replacement floor as well as the original wall.
			foreach ( var player in scene.GetAllComponents<PlayerController>() )
				foreach ( var tag in player.Tags )
					Pairs[(FrameTag, tag)] = Result.Collide;
			Pairs[(FrameTag, TravellerTag)] = Result.Collide;
			// The static world is replaced by the environment; brush entities and props still collide as usual.
			Pairs[(TravellerTag, StaticWorldTag)] = Result.Ignore;
			Pairs[(ShadowTag, StaticWorldTag)] = Result.Ignore;
			Pairs[(ShadowTag, FrameTag)] = Result.Ignore;
			Pairs[(ShadowTag, TravellerTag)] = Result.Ignore;
			Pairs[(ShadowTag, ShadowTag)] = Result.Ignore;
			OnValidate();
		}
	}

	/// <summary>Bounds of the collision geometry in front of a portal.</summary>
	BBox SimulationBounds()
	{
		var corners = new[]
		{
			new Vector3( 0, -SimAcross / 2, -SimUp / 2 ), new Vector3( SimForward, SimAcross / 2, SimUp / 2 )
		};
		return new BBox( corners[0], corners[1] ).Transform( WorldTransform );
	}

	/// <summary>The local world (in front of the portal) as convex pieces and mesh triangles, in world space.</summary>
	void GatherFront( PortalWorldGeometry geometry, List<List<Vector3>> hulls, List<Vector3> meshPoints, List<int> meshIndices )
	{
		var n = WorldRotation.Forward;
		var d = Vector3.Dot( n, WorldPosition );
		ReadOnlySpan<Keep> front = [new Keep( -n, -(d + WorldWallSeparation) )];
		var bounds = SimulationBounds();
		foreach ( var piece in geometry.Pieces )
		{
			if ( !piece.Bounds.Overlaps( bounds ) || !BoundsReach( piece.Bounds, front ) ) continue;
			if ( piece.Convex )
			{
				if ( Convex( piece.Points, piece.Indices, front ) is { } hull ) hulls.Add( hull );
			}
			else Triangles( piece.Points, piece.Indices, front, meshPoints, meshIndices );
		}
	}

	/// <summary>
	/// The wall behind the portal with the hole cut through it, and a thin lining around the opening.
	/// </summary>
	void GatherWall( PortalWorldGeometry geometry, List<List<Vector3>> hulls, List<Vector3> meshPoints, List<int> meshIndices )
	{
		var n = WorldRotation.Forward;
		var up = WorldRotation.Up;
		var right = WorldRotation.Right;
		var c = WorldPosition;
		var d = Vector3.Dot( n, c );
		float Along( Vector3 axis, float amount ) => Vector3.Dot( axis, c ) + amount;

		var behind = new Keep( n, d - WallTubeOffset );
		var wallBounds = new BBox( new Vector3( -WallFarDist / 2, -WallFarDist, -WallFarDist ), new Vector3( 0, WallFarDist, WallFarDist ) ).Transform( WorldTransform );

		// The hole's column through the wall, and the four regions of wall around it.
		ReadOnlySpan<Keep> hole = [behind, new Keep( up, Along( up, HoleHalfHeight ) ), new Keep( -up, Along( -up, HoleHalfHeight ) ),
			new Keep( -right, Along( -right, HoleHalfWidth ) ), new Keep( right, Along( right, HoleHalfWidth ) )];
		var rim = HoleHalfHeight + WallMinThickness;
		var side = HoleHalfWidth + WallMinThickness;
		Keep[][] around =
		[
			[behind, new Keep( -up, Along( -up, -rim ) )],
			[behind, new Keep( up, Along( up, -rim ) )],
			[behind, new Keep( up, Along( up, rim ) ), new Keep( -up, Along( -up, rim ) ), new Keep( right, Along( right, -side ) )],
			[behind, new Keep( up, Along( up, rim ) ), new Keep( -up, Along( -up, rim ) ), new Keep( -right, Along( -right, -side ) )]
		];

		ReadOnlySpan<Keep> behindOnly = [behind];
		foreach ( var piece in geometry.Pieces )
		{
			if ( !piece.Bounds.Overlaps( wallBounds ) || !BoundsReach( piece.Bounds, behindOnly ) ) continue;
			if ( piece.Convex )
			{
				if ( Convex( piece.Points, piece.Indices, behindOnly ) is not { } wall ) continue;
				// A brush no part of which is in the hole is kept whole.
				if ( Convex( piece.Points, piece.Indices, hole ) is null )
				{
					hulls.Add( wall );
					continue;
				}
				foreach ( var region in around )
					if ( Convex( piece.Points, piece.Indices, region ) is { } cut ) hulls.Add( cut );
			}
			else
			{
				foreach ( var region in around ) Triangles( piece.Points, piece.Indices, region, meshPoints, meshIndices );
			}
		}

		// The tube: the hole's lip, so there's always an edge to catch on even in a paper-thin wall.
		var front = d - WallTubeOffset;
		var back = d - WallTubeOffset - WallTubeDepth;
		void Lip( float upMin, float upMax, float rightMin, float rightMax )
		{
			var lip = new List<Vector3>( 8 );
			foreach ( var depth in new[] { front, back } )
				foreach ( var u in new[] { upMin, upMax } )
					foreach ( var r in new[] { rightMin, rightMax } )
						lip.Add( c + n * (depth - d) + up * u + right * r );
			hulls.Add( lip );
		}
		Lip( HoleHalfHeight, rim, -side, side );
		Lip( -rim, -HoleHalfHeight, -side, side );
		Lip( -HoleHalfHeight, HoleHalfHeight, -side, -HoleHalfWidth );
		Lip( -HoleHalfHeight, HoleHalfHeight, HoleHalfWidth, side );
	}

	/// <summary>The local world and wall, built when the portal is placed.</summary>
	void EnsureLocalEnvironment()
	{
		if ( _localEnvironment.IsValid() ) return;
		var geometry = PortalWorldGeometry.Of( Scene );
		var hulls = new List<List<Vector3>>();
		var meshPoints = new List<Vector3>();
		var meshIndices = new List<int>();
		GatherFront( geometry, hulls, meshPoints, meshIndices );
		GatherWall( geometry, hulls, meshPoints, meshIndices );
		_localEnvironment = BuildEnvironment( "Portal environment", hulls, meshPoints, meshIndices, WorldTransform );
	}

	/// <summary>The linked portal's local world, brought round behind this one; rebuilt when either portal moves.</summary>
	void EnsureRemoteEnvironment()
	{
		if ( !IsLinked ) return;
		if ( _remoteEnvironment.IsValid() && _remoteBuiltFor == Linked && _remoteBuiltAt == Linked.WorldTransform ) return;
		DestroyRemoteEnvironment();
		var hulls = new List<List<Vector3>>();
		var meshPoints = new List<Vector3>();
		var meshIndices = new List<int>();
		Linked.GatherFront( PortalWorldGeometry.Of( Scene ), hulls, meshPoints, meshIndices );
		foreach ( var hull in hulls )
			for ( var i = 0; i < hull.Count; i++ ) hull[i] = Linked.ThroughPoint( hull[i] );
		for ( var i = 0; i < meshPoints.Count; i++ ) meshPoints[i] = Linked.ThroughPoint( meshPoints[i] );
		_remoteEnvironment = BuildEnvironment( "Portal remote environment", hulls, meshPoints, meshIndices, WorldTransform );
		_remoteBuiltFor = Linked;
		_remoteBuiltAt = Linked.WorldTransform;
	}

	GameObject BuildEnvironment( string name, List<List<Vector3>> hulls, List<Vector3> meshPoints, List<int> meshIndices, Transform space )
	{
		var builder = Model.Builder;
		var any = false;
		foreach ( var hull in hulls )
		{
			if ( hull.Count < 4 ) continue;
			builder.AddCollisionHull( hull.Select( p => space.PointToLocal( p ) ).ToList() );
			any = true;
		}
		if ( meshIndices.Count >= 3 )
		{
			builder.AddCollisionMesh( meshPoints.Select( p => space.PointToLocal( p ) ).ToList(), meshIndices );
			any = true;
		}
		var go = new GameObject( GameObject, true, name );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.NetworkMode = NetworkMode.Never;
		go.Tags.Add( FrameTag );
		if ( !any ) return go;
		var collider = go.AddComponent<ModelCollider>( false );
		collider.Model = builder.Create();
		collider.Static = true;
		collider.Enabled = true;
		return go;
	}

	/// <summary>
	/// Only enable collision while an object is travelling to avoid collisions with
	/// another portal's copy of the world.
	/// </summary>
	void SetEnvironmentsActive( bool active )
	{
		foreach ( var go in new[] { _localEnvironment, _remoteEnvironment } )
			if ( go.IsValid() && go.Enabled != active ) go.Enabled = active;
	}

	void DestroyEnvironments()
	{
		if ( _localEnvironment.IsValid() ) _localEnvironment.Destroy();
		_localEnvironment = null;
		DestroyRemoteEnvironment();
	}

	void DestroyRemoteEnvironment()
	{
		if ( _remoteEnvironment.IsValid() ) _remoteEnvironment.Destroy();
		_remoteEnvironment = null;
		_remoteBuiltFor = null;
	}
}
