using System;
using System.Linq;
using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace Prey;

/// <summary>
/// How Phantoms get out of a fight that doesn't go their way: gone from where they've just been hit, and hidden in wait once
/// they've had no luck for a while. The host decides it all.
/// </summary>
public sealed partial class Typhon
{
	/// <summary>Where it's shifting to.</summary>
	Vector3 shiftsTo;
	TimeUntil nextFlight, flightIn, nextAmbush;
	bool flies;

	/// <summary>Since it last hurt anyone in this fight, and how long it puts up with that.</summary>
	TimeSince sinceDealt;
	float patience = 50;

	/// <summary>It crouches somewhere and waits.</summary>
	internal bool Crouches => Action?.StartsWith( "lurk_" ) == true && current?.Kind == MoveKind.Show && Action != "lurk_out";

	/// <summary>It has just been hurt. Whether it's going to be somewhere else in a moment.</summary>
	bool ShiftsAway( float damage )
	{
		if ( Kind.Rig != Rig.Phantom || Playable || Nulled || Stuck || Dazed || flies || !nextFlight || current?.Kind is not (null or MoveKind.Show or MoveKind.Strike or MoveKind.Shoot) || Opening is not null )
			return false;
		bool found = Crouches;
		if ( !found && (recentDamage < MaxHealth * 0.03f || Game.Random.Float() > 0.55f) )
			return false;
		nextFlight = Game.Random.Float( 3.5f, 4.5f );
		(flies, flightIn) = (true, 0.25f);
		if ( Action is null || found )
			Interrupt( Game.Random.FromArray( Kind.Rig.Flinches ) );
		return true;
	}

	void UpdateFlight()
	{
		if ( Mood != TyphonMood.Combat )
			sinceDealt = 0;
		if ( !flies || !flightIn )
			return;
		flies = false;
		if ( !Nulled && !Stuck && !Dazed && !Airborne && PlaceToShift( FindTarget() ) is { } spot )
			ShiftTo( spot );
	}

	/// <summary>Is somewhere else, as fast as it can.</summary>
	internal bool ShiftTo( Vector3 spot )
	{
		float yaw = MathX.NormalizeDegrees( Rotation.LookAt( (spot - WorldPosition).WithZ( 0 ) ).Yaw() - WorldRotation.Yaw() );
		if ( yaw > 180 )
			yaw -= 360;
		if ( Kind.Find( MathF.Abs( yaw ) < 45 ? "vanish_ahead" : MathF.Abs( yaw ) > 135 ? "vanish_back" : yaw > 0 ? "vanish_left" : "vanish_right" ) is not { } move )
			return false;
		shiftsTo = spot;
		Interrupt( move );
		return true;
	}

	/// <summary>Somewhere that it can get to in a straight line, best out of sight.</summary>
	Vector3? PlaceToShift( GameObject foe )
	{
		Vector3? best = null;
		float most = float.MinValue;
		var up = Middle - WorldPosition;
		for ( int i = 0; i < 18; i++ )
		{
			var to = WorldPosition + Rotation.FromYaw( Game.Random.Float( 360 ) ).Forward * Game.Random.Float( 4, i < 12 ? 12 : 20 ) * Space.Metre;
			to = Movement?.ProjectPoint( to ) ?? to;
			float far = (to - WorldPosition).WithZ( 0 ).Length / Space.Metre;
			if ( far < 3.5f || MathF.Abs( to.z - WorldPosition.z ) > 1.5f * Space.Metre )
				continue;
			if ( Scene.Trace.Sphere( Kind.Radius * 0.8f * Space.Metre, Middle, to + up ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( alive ).Run().Hit )
				continue;
			float worth = Game.Random.Float( 0, 4 );
			if ( foe.IsValid() )
			{
				float apart = to.Distance( foe.WorldPosition ) / Space.Metre;
				worth += (SeenFrom( foe, to + up ) ? 0 : 8) - (apart < 4 ? 8 : 0) - (apart > 18 ? 4 : 0);
			}
			if ( worth > most )
				(best, most) = (to, worth);
		}
		return best;
	}

	void ActFlight( Move move, float from, float to )
	{
		// All the way there while it's no more than smoke
		float begins = 0.1f, ends = animator.LastBegins + 0.18f;
		float a = MathF.Max( from, begins ), b = MathF.Min( to, ends );
		if ( b > a )
			Travel( (shiftsTo - WorldPosition).WithZ( 0 ) * Math.Clamp( (b - a) / (ends - a), 0, 1 ) );
		if ( to < animator.LastBegins )
			WorldRotation *= animator.MotionBetween( from, to ).Rotation;
		else if ( grudge.IsValid() )
			TurnTo( grudge.WorldPosition, Time.Delta );
		if ( animator.Finished )
			Do( null );
	}

	// ---- In wait

	/// <summary>It has got nowhere with whom it fights, and would rather have them come to it.</summary>
	BaseSchedule WantsToAmbush( GameObject foe )
	{
		if ( !Kind.Lurks || Fleeting || !foe.IsValid() || !nextAmbush || sinceDealt < patience )
			return null;
		nextAmbush = 6;
		if ( PlaceToAmbush( foe ) is not { } spot )
			return null;
		var ambush = GetSchedule<TyphonAmbushSchedule>();
		(ambush.Spot, ambush.Foe) = (spot, foe);
		return ambush;
	}

	/// <summary>Somewhere near that can't be seen from where they are.</summary>
	Vector3? PlaceToAmbush( GameObject foe )
	{
		Vector3? best = null;
		float least = float.MaxValue;
		for ( int i = 0; i < 28; i++ )
		{
			var to = WorldPosition + Rotation.FromYaw( Game.Random.Float( 360 ) ).Forward * Game.Random.Float( 1, 25 ) * Space.Metre;
			if ( Movement?.ProjectPoint( to ) is not { } spot || MathF.Abs( spot.z - WorldPosition.z ) > 7 * Space.Metre || spot.Distance( foe.WorldPosition ) < 5 * Space.Metre )
				continue;
			float far = spot.Distance( WorldPosition ) + Game.Random.Float( 0, 150 );
			if ( far < least && !SeenFrom( foe, spot + Vector3.Up * 20 ) && !SeenFrom( foe, spot + Vector3.Up * EyeHeight ) )
				(best, least) = (spot, far);
		}
		return best;
	}

	/// <summary>Waits for them to come by. Whether it's still at it.</summary>
	internal bool Ambush( GameObject foe, float waited )
	{
		if ( Action is not null && !Crouches || Stuck || Dazed )
			return EndAmbush();
		if ( Action is null )
			Do( Kind.Find( Game.Random.Float() < 0.5f ? "lurk_a" : "lurk_b" ) );
		if ( !foe.IsValid() || !IsLiveTarget( foe ) )
			foe = FindTarget();
		if ( foe is null || waited > 30 )
		{
			Do( Kind.Find( "lurk_out" ) );
			return EndAmbush();
		}

		TurnTo( foe.WorldPosition, 0.02f );
		float far = DistanceTo( foe );
		// It settles down first, unless they're right there
		if ( far > 14 || far > 3.5f && waited < 1 || !Sees( foe ) )
			return true;
		Do( Kind.Find( far < 3.5f || Nulled ? "lurk_strike" : "shift" ), foe );
		return EndAmbush();
	}

	bool EndAmbush()
	{
		sinceDealt = 0;
		patience = Game.Random.Float( 45, 60 );
		nextAmbush = 6;
		return false;
	}
}

/// <summary>Goes to where it can't be seen, and waits there for whom it's after.</summary>
public sealed class TyphonAmbushSchedule : BaseSchedule
{
	public Vector3 Spot { get; set; }
	public GameObject Foe { get; set; }
	public override int Priority => 38;
	public override bool Interruptible => false;

	protected override void OnStart()
	{
		var spot = Spot;
		AddTask( new TyphonGoTask( () => spot, 0.6f, true ) { Longest = 10 } );
		AddTask( new TyphonAmbushTask( Foe ) );
	}
}

public sealed class TyphonAmbushTask( GameObject foe ) : BaseTask
{
	TimeSince started, looked;

	protected override void OnStart()
	{
		started = 0;
		Npc.Movement?.Stop();
	}

	protected override TaskResult OnUpdate()
	{
		if ( looked < 0.1f )
			return TaskResult.Running;
		looked = 0;
		return ((Typhon)Npc).Ambush( foe, started ) ? TaskResult.Running : TaskResult.Success;
	}
}
