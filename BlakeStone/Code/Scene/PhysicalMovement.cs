using Sandbox;
using Sandbox.Navigation;
using System;
using System.Collections.Generic;

namespace BlakeStone;

public sealed partial class BlakeActor
{
	// Off the original grid, the Sandbox physics world supplies brush traces.
	Vector3 motion, navGoal, navSample, navProgress;
	float vertical, movedAt, navCheck, navStuck, retry, repathAt, progressAt;
	IReadOnlyList<NavMeshPathPoint> nav;
	int navIndex;

	bool VisiblePoint( Component p, out Vector3 point )
	{
		var center = BlakeWorld.AimCenter( p );
		var pc = p as PlayerController;
		var extent = pc.IsValid() ? new Vector3( pc.BodyRadius * 2, pc.BodyRadius * 2, pc.BodyHeight ) : p.GameObject.GetBounds().Size;
		for ( int i = 0; i < 8; i++ )
		{
			point = i switch
			{
				0 => center,
				1 => pc.IsValid() ? pc.EyePosition : center + Vector3.Up * (.4f * extent.z),
				2 => center + Vector3.Up * (.25f * extent.z),
				3 => center - Vector3.Up * (.25f * extent.z),
				_ => center + p.WorldRotation * Rotation.FromYaw( (i - 4) switch { 0 => 0, 1 => 180, 2 => 90, _ => 270 } ).Forward * (.4f * (i < 6 ? extent.x : extent.y))
			};
			var trace = Scene.Trace.Ray( Center, point ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
			if ( BlakeWorld.HitTarget( trace, p ) ) return true;
		}
		point = default;
		return false;
	}

	bool Reachable( Component p )
	{
		var bounds = p.GameObject.GetBounds();
		if ( p is PlayerController pc )
		{
			var radius = new Vector3( pc.BodyRadius, pc.BodyRadius, 0 );
			bounds = new BBox( pc.WorldPosition - radius, pc.WorldPosition + radius + Vector3.Up * pc.BodyHeight );
		}
		float lo = Math.Max( WorldPosition.z, bounds.Mins.z );
		float hi = Math.Min( WorldPosition.z + box.Scale.z, bounds.Maxs.z );
		if ( hi <= lo ) return false;
		var from = Center.WithZ( Math.Clamp( Center.z, lo + (hi - lo) * .1f, hi - (hi - lo) * .1f ) );
		var hit = Scene.Trace.Ray( from, bounds.ClosestPoint( from ) ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
		return BlakeWorld.HitTarget( hit, p );
	}

	BBox Hull( float bottom, float top )
	{
		var half = box.Scale.x / 2;
		return new BBox( new Vector3( -half, -half, bottom ), new Vector3( half, half, top ) );
	}

	float? Ground( Vector3 pos )
	{
		var top = pos + Vector3.Up * 18;
		var bottom = pos + Vector3.Down * 4096;
		if ( !World.Portable && Inside( pos ) )
		{
			var line = Scene.Trace.Ray( top, bottom ).IgnoreGameObjectHierarchy( GameObject )
				.WithoutTags( "trigger", "player", "blakeactor" ).Run();
			return line.Hit && !line.StartedSolid ? line.EndPosition.z : null;
		}
		var floor = Scene.Trace.Box( Hull( 0, 2 ), top + Vector3.Up * .03125f, bottom )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player", "blakeactor" ).Run();
		float? ground = floor.Hit && !floor.StartedSolid && floor.Normal.z >= .7f ? floor.EndPosition.z : null;
		return ground;
	}

	Vector3 groundAt;
	float? groundZ;
	float checkAt;

	bool GravityStep( float dt )
	{
		var pos = WorldPosition;
		if ( groundAt != pos || Time.Now >= checkAt || !groundZ.HasValue )
		{
			groundAt = pos;
			groundZ = Ground( pos );
			checkAt = Time.Now + 1;
		}
		float? floor = groundZ;
		float z;
		if ( floor - pos.z is >= -10 and <= 18 )
		{
			z = floor.Value;
			vertical = 0;
		}
		else
		{
			vertical -= 600 * dt;
			z = pos.z + vertical * dt;
			if ( z <= floor ) { z = floor.Value; vertical = 0; }
		}
		if ( z < pos.z && (World.Portable || !Inside( pos )) )
		{
			var tr = Scene.Trace.Box( Hull( .03125f, box.Scale.z ), pos, pos.WithZ( z ) )
				.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player", "blakeactor" ).Run();
			if ( tr.Hit || tr.StartedSolid )
			{
				if ( tr.StartedSolid ) groundZ = null;
				vertical = 0;
				z = tr.StartedSolid ? pos.z : Math.Min( pos.z, tr.EndPosition.z + .03125f );
			}
		}
		if ( z < -16000 )
		{
			if ( Health > 0 ) Hit( new DamageInfo( Health + 1000, GameObject, GameObject ) );
			return IsValid && !GameObject.IsDestroyed;
		}
		if ( z != pos.z )
		{
			WorldPosition = pos.WithZ( z );
			Position = WorldPosition - World.WorldPosition;
		}
		return true;
	}

	SceneTraceResult Brush( BBox bounds, Vector3 from, Vector3 to ) =>
		Scene.Trace.Box( bounds, from, to ).IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "player", "blakeactor" ).Run();

	MoveResult PhysicalStep( Vector3 move )
	{
		if ( move.LengthSquared <= .0009765625f ) return MoveResult.Blocked;
		var pos = WorldPosition;
		var hull = Hull( 2, box.Scale.z );
		var direct = Brush( hull, pos, pos + move );
		var end = direct.StartedSolid ? pos : direct.EndPosition;
		float progress = (end - pos).WithZ( 0 ).Length;
		if ( direct.StartedSolid || direct.Hit )
		{
			var up = Brush( hull, pos, pos + Vector3.Up * 18 );
			if ( !up.StartedSolid )
			{
				var across = Brush( hull, up.EndPosition, up.EndPosition + move );
				if ( !across.StartedSolid )
				{
					var down = Brush( hull, across.EndPosition, across.EndPosition + Vector3.Down * 28 );
					var step = down.EndPosition + Vector3.Up * 2;
					float dist = (step - pos).WithZ( 0 ).Length;
					if ( down.Hit && !down.StartedSolid && down.Normal.z >= .7f && step.z - pos.z <= 18.03125f && dist > progress + .1f )
					{
						end = step;
						progress = dist;
					}
				}
			}
		}
		if ( progress < move.Length * .5f ) return MoveResult.Blocked;
		if ( Occupied( end - World.WorldPosition, box.Scale.x / 2, box.Scale.z ) ||
			Ground( end ) is not { } ground || end.z - ground > 72 ) return MoveResult.Blocked;
		WorldPosition = end;
		Position = end - World.WorldPosition;
		return MoveResult.Moved;
	}

	bool QueueBehind( Vector3 dir, float step )
	{
		foreach ( var a in World.Actors )
		{
			if ( a == this || !a.IsValid() || !a.Solid || Time.Now - a.movedAt > .25f || a.motion.Dot( dir ) <= .5f ) continue;
			var delta = a.Position - Position;
			if ( delta.Dot( dir ) <= 0 || delta.z >= box.Scale.z || delta.z <= -a.box.Scale.z ) continue;
			var d = delta - dir * step;
			float extent = (a.Def.Width + Def.Width) / 2;
			if ( Math.Abs( d.x ) < extent && Math.Abs( d.y ) < extent ) return true;
		}
		return false;
	}

	[ConVar( "bstone_npc_bsp_avoidance" )] public static bool Avoidance { get; set; } = true;

	Vector3 Avoid( Vector3 dir )
	{
		if ( !Avoidance ) return dir;
		var hull = Hull( Math.Min( 20, box.Scale.z - 1 ), box.Scale.z );
		bool Blocked( int angle )
		{
			var v = Rotation.FromYaw( angle ) * dir * 30;
			var tr = Brush( hull, WorldPosition, WorldPosition + v );
			return tr.Hit && !tr.StartedSolid || Occupied( Position + v, box.Scale.x / 2, box.Scale.z );
		}
		bool left = Blocked( -35 );
		return left == Blocked( 35 ) ? dir : Rotation.FromYaw( left ? 18 : -18 ) * dir;
	}

	bool PhysicalPursuit( Vector3 target, float dt, bool memoryOnly )
	{
		float now = Time.Now;
		var goal = target;
		if ( !Scene.NavMesh.IsEnabled ) { nav = null; navCheck = navStuck = 0; }
		else
		{
			if ( !memoryOnly && now >= navCheck )
			{
				if ( navCheck == 0 || (Position - navSample).LengthSquared > 36 ) navStuck = 0;
				else if ( navStuck == 0 ) navStuck = now;
				navSample = Position;
				navCheck = now + .4f;
			}
			if ( memoryOnly || nav != null || navStuck > 0 && now - navStuck > 1.2f )
			{
				float change = (target - navGoal).LengthSquared;
				if ( (Position - navProgress).LengthSquared > 16 ) { navProgress = Position; progressAt = now; }
				if ( (now >= retry || change >= 1) && (nav == null || change > 1 || now - progressAt >= 1 && now >= repathAt) )
				{
					navGoal = target;
					navProgress = Position;
					progressAt = now;
					repathAt = now + .5f;
					var path = Scene.NavMesh.CalculatePath( new CalculatePathRequest { Start = WorldPosition, Target = World.WorldPosition + goal } );
					nav = path.Status == NavMeshPathStatus.Complete && path.Points.Count > 0 ? path.Points : null;
					navIndex = 0;
					retry = nav == null ? now + 1 : 0;
				}
				if ( nav != null ) goal = nav[navIndex].Position - World.WorldPosition;
			}
		}
		var delta = (goal - Position).WithZ( 0 );
		if ( (memoryOnly || nav != null) && (delta.LengthSquared <= 24 * 24 || Settle()) )
		{
			if ( nav != null && ++navIndex < nav.Count ) return false;
			nav = null;
			navStuck = navCheck = 0;
			return true;
		}
		var dir = Avoid( delta.Normal );
		Sweep( dir, Def.Speed * Def.ChaseFactor * dt, nav != null );
		if ( memoryOnly ) { Face( dir, dt ); Enter( "chase" ); }
		return false;
	}
}
