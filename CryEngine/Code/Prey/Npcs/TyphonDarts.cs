using System;
using System.Linq;
using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace Prey;

/// <summary>
/// How Mimics fight and get about: in darts, from one side of whom they're after to the other, off walls, and never for long
/// where one looks. The host decides it all.
/// </summary>
public sealed partial class Typhon
{
	/// <summary>When it strikes again, when it slips aside again, and when it looks for a wall again.</summary>
	TimeUntil nextStrike, nextSlip, nextWall;

	/// <summary>What it's about to do, which it has made up its mind about.</summary>
	Move planned;
	TimeSince sincePlanned;

	/// <summary>Where on a wall it's on its way to, what's in front of that, and how long it takes to get there.</summary>
	Vector3 wallAt, wallFacing;
	float wallTime, wallHold;
	bool clings;
	TimeSince sinceWall;

	/// <summary>It's ready to go for them, rather than to keep going around them.</summary>
	internal bool Hungry => nextStrike;

	Move PlanDart( GameObject target )
	{
		float distance = DistanceTo( target );
		if ( planned is not null && sincePlanned < 0.4f && distance <= planned.Far * 1.2f )
			return planned;
		planned = PickDart( target, distance );
		sincePlanned = 0;
		return planned;
	}

	Move PickDart( GameObject target, float distance )
	{
		if ( nextSlip && distance is > 1.2f and < 13 )
		{
			// Only when there's something to slip away from, but that isn't asked every frame
			nextSlip = 0.15f;
			if ( IsLookedAtBy( target ) && Slip( distance < 2.2f ? new[] { "step_back", "dodge_back", "step_left", "step_right" } : new[] { "step_left", "step_left_b", "step_right", "step_right_b" } ) is { } slip )
				return slip;
		}
		if ( !nextStrike )
			return null;

		bool? clear = null;
		var able = Kind.Moves.Where( x => x.Weight > 0 && !(Nulled && IsPower( x )) && distance >= x.Near && distance <= x.Far && Rested( x ) && (x.Far < 4 || (clear ??= Sees( target ))) && (x.Kind != MoveKind.Wall || FindWall( target )) ).ToArray();
		float pick = Game.Random.Float() * able.Sum( x => x.Weight );
		foreach ( var move in able )
		{
			pick -= move.Weight;
			if ( pick <= 0 )
				return move;
		}
		return null;
	}

	/// <summary>It does something, and won't do the like again at once.</summary>
	void Darted( Move move )
	{
		planned = null;
		if ( move is null )
			return;
		if ( move.Kind == MoveKind.Aside )
			nextSlip = Game.Random.Float( 1.1f, 2.8f );
		else if ( move.Damage > 0 )
			nextStrike = Assets.Rig.LengthOf( move ) + Game.Random.Float( 0.4f, 1.5f );
	}

	/// <summary>One of these ways out that it hasn't just taken and that has room, or null.</summary>
	internal Move Slip( params string[] names )
		=> names.OrderBy( _ => Game.Random.Float() ).Select( Kind.Find ).FirstOrDefault( x => x is not null && Rested( x ) && HasRoom( x ) );

	/// <summary>Whether a move takes it over open ground.</summary>
	internal bool HasRoom( Move move )
	{
		if ( Airborne || Assets?.Rig.Clip( move.Clips[^1] ) is not { } clip )
			return false;
		var goes = WorldRotation * clip.Motion[^1].Position.WithZ( 0 );
		float radius = Kind.Radius * Space.Metre * 0.8f;
		var from = WorldPosition + Vector3.Up * (radius + 18);
		if ( Scene.Trace.Sphere( radius, from, from + goes ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run().Hit )
			return false;
		var over = WorldPosition + goes;
		return Scene.Trace.Ray( over + Vector3.Up * 24, over - Vector3.Up * 30 ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player", "npc" ).Run().Hit;
	}

	/// <summary>Whether someone has it in front of them. Who isn't a player always does.</summary>
	bool IsLookedAtBy( GameObject target )
	{
		if ( target.GetComponent<PlayerController>() is not { } player )
			return true;
		var from = player.WorldPosition + Vector3.Up * player.CurrentHeight * 0.9f;
		return Vector3.GetAngle( player.EyeAngles.ToRotation().Forward, Middle - from ) < 28;
	}

	/// <summary>Looks for a wall to the side, with whom it's after in reach of it.</summary>
	bool FindWall( GameObject target )
	{
		if ( !nextWall )
			return false;
		nextWall = 0.35f;
		var to = (target.WorldPosition - WorldPosition).WithZ( 0 ).Normal;
		var from = Middle;
		foreach ( float yaw in new float[] { 40, -40, 65, -65, 90, -90, 115, -115 }.OrderBy( _ => Game.Random.Float() ).Take( 5 ) )
		{
			var way = Rotation.FromYaw( yaw ) * to * 5.5f * Space.Metre + Vector3.Up * Game.Random.Float( 0.9f, 1.9f ) * Space.Metre;
			var wall = Scene.Trace.Ray( from, from + way ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "npc", "player" ).IgnoreDynamic().Run();
			if ( !wall.Hit || wall.StartedSolid || wall.Distance < 1.3f * Space.Metre || MathF.Abs( wall.Normal.z ) > 0.2f )
				continue;
			var at = wall.HitPosition + wall.Normal * Kind.Radius * 1.15f * Space.Metre;
			float far = at.Distance( target.WorldPosition ) / Space.Metre;
			if ( far is < 1.5f or > 10 || Scene.Trace.Ray( at, MiddleOf( target ) ).IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( target ).WithoutTags( "trigger", "npc", "player" ).IgnoreDynamic().Run().Hit )
				continue;
			(wallAt, wallFacing) = (at - Vector3.Up * Kind.Height * 0.5f * Space.Metre, wall.Normal.WithZ( 0 ).Normal);
			return true;
		}
		return false;
	}

	void BeginWall()
	{
		var to = wallAt - WorldPosition;
		wallTime = Math.Clamp( to.Length / (10 * Space.Metre), 0.28f, 0.55f );
		wallHold = Game.Random.Float( 0.12f, 0.4f );
		(clings, sinceWall) = (false, 0);
		WorldRotation = Rotation.LookAt( -wallFacing );
		float gravity = MathF.Max( -Scene.PhysicsWorld.Gravity.z, 100 );
		Throw( (to / wallTime).WithZ( to.z / wallTime + gravity * wallTime / 2 ) );
	}

	void ActWall()
	{
		if ( !clings )
		{
			if ( sinceWall < wallTime && WorldPosition.Distance( wallAt ) > 8 )
				return;
			// Something was in the way
			if ( WorldPosition.Distance( wallAt ) > 45 )
			{
				Do( null );
				return;
			}
			(clings, sinceWall) = (true, 0);
		}

		if ( GetComponent<Rigidbody>() is { } held )
			held.Velocity = Vector3.Zero;
		WorldPosition = Vector3.Lerp( WorldPosition, wallAt, Math.Clamp( Time.Delta * 25, 0, 1 ) );
		if ( sinceWall < wallHold )
			return;
		if ( Target.IsValid() && IsLiveTarget( Target ) && Kind.Find( "leap_wall" ) is { } leap )
			Do( leap, Target );
		else
			Do( null );
	}
}

/// <summary>Goes about someone in darts, until it goes for them.</summary>
public sealed class TyphonDartTask( GameObject target ) : BaseTask
{
	TimeSince started;
	TimeUntil next;
	float side;
	Vector3 goal;

	protected override void OnStart()
	{
		started = 0;
		next = 0;
		side = Game.Random.Float() < 0.5f ? -1 : 1;
	}

	protected override TaskResult OnUpdate()
	{
		var npc = (Typhon)Npc;
		if ( !target.IsValid() || !BaseNpc.IsLiveTarget( target ) || npc.Movement is not { } movement )
			return TaskResult.Failed;
		if ( npc.IsAirborne )
			return TaskResult.Running;
		if ( started > 0.12f && npc.PickMove( target ) is not null || started > 5 )
			return TaskResult.Success;
		npc.Face( target, Time.Delta );
		if ( !next && npc.WorldPosition.Distance( goal ) > 24 )
			return TaskResult.Running;

		var random = Game.Random;
		var away = (npc.WorldPosition - target.WorldPosition).WithZ( 0 );
		float distance = away.Length / Space.Metre, speed = movement.RunSpeed;
		away = distance > 0.1f ? away.Normal : Rotation.FromYaw( random.Float( 360 ) ).Forward;
		if ( random.Float() < 0.72f )
			side = -side;

		if ( distance > 6.5f || npc.Hungry && distance > 2.2f && random.Float() < 0.6f )
		{
			// Closer, but never straight at them. Around corners it knows the way by itself
			float wide = Math.Clamp( distance * 0.16f, 0.6f, 2.2f ) * random.Float( 0.5f, 1.3f ), ahead = MathF.Min( distance * 0.6f, 5.5f );
			var to = npc.WorldPosition + (-away * ahead + away.Cross( Vector3.Up ) * side * wide) * Space.Metre;
			goal = distance > 4 && Clear( npc, to ) && movement.ProjectPoint( to ) is { } there ? there : target.WorldPosition + away * 1.3f * Space.Metre;
			next = random.Float( 0.28f, 0.55f );
		}
		else if ( random.Float() < 0.16f )
		{
			// It stops dead, and is off again
			movement.Stop();
			goal = npc.WorldPosition + Vector3.Up * 1000;
			next = random.Float( 0.1f, 0.35f );
			return TaskResult.Running;
		}
		else
		{
			var around = Rotation.FromYaw( side * random.Float( 35, 105 ) ) * away;
			var to = target.WorldPosition + around * random.Float( 2.4f, 5.2f ) * Space.Metre;
			goal = Clear( npc, to ) && movement.ProjectPoint( to ) is { } there ? there : target.WorldPosition + away * random.Float( 2, 4 ) * Space.Metre;
			speed *= random.Float( 0.55f, 1 );
			next = random.Float( 0.3f, 0.75f );
		}
		movement.MoveTo( goal, 12, speed, target );
		return TaskResult.Running;
	}

	static bool Clear( Typhon npc, Vector3 to )
		=> !npc.Scene.Trace.Ray( npc.Middle, to.WithZ( npc.Middle.z ) ).IgnoreGameObjectHierarchy( npc.GameObject ).WithoutTags( "trigger", "npc", "player" ).IgnoreDynamic().Run().Hit;

	protected override void OnEnd() => Npc.Movement?.Stop();
}

/// <summary>With nobody about, it scurries here and there, and looks into things.</summary>
public sealed class TyphonProwlSchedule : BaseSchedule
{
	protected override void OnStart()
	{
		var npc = (Typhon)Npc;
		var random = Game.Random;
		float pick = random.Float();
		if ( pick < 0.24f )
		{
			AddTask( new TyphonMoveTask( random.FromArray( npc.Kind.Rig.Fidgets ), null ) { Calm = true } );
			return;
		}
		if ( pick < 0.42f && (npc.Kind.Find( "hop" ) is { } hop && random.Float() < 0.5f && npc.HasRoom( hop ) ? hop : npc.Slip( "step_left", "step_right", "step_back", "step_left_b" )) is { } sudden )
		{
			AddTask( new TyphonMoveTask( sudden, null ) );
			return;
		}

		// A few short dashes, with a look around after each
		for ( int i = random.Int( 1, 3 ); i > 0; i-- )
		{
			float far = random.Float( 1.5f, 6 ) * Space.Metre, yaw = random.Float( 360 );
			Vector3? spot = null;
			AddTask( new TyphonGoTask( () => spot ??= npc.Movement?.ProjectPoint( npc.WorldPosition + Rotation.FromYaw( yaw ).Forward * far ) ?? npc.WorldPosition, 0.4f, true )
				{ Longest = 2.5f, Gives = true, Calm = true, Speed = random.Float() < 0.25f ? npc.Kind.WalkSpeed : random.Float( 4, 8 ) } );
			AddTask( new WaitTask( random.Float( 0.1f, 1.1f ) ) );
		}
	}
}
