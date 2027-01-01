using System;
using System.Linq;
using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace Prey;

/// <summary>What the game's weapons do to Typhon other than hurt them: foam, electricity, lures and nullwaves.</summary>
public sealed partial class Typhon
{
	/// <summary>Foam has it.</summary>
	[Sync( SyncFlags.FromHost ), Change( nameof( OnHeld ) )] public bool Stuck { get; private set; }

	/// <summary>Electricity went through it.</summary>
	[Sync( SyncFlags.FromHost ), Change( nameof( OnHeld ) )] public bool Dazed { get; private set; }

	/// <summary>It can do nothing that isn't done with its body.</summary>
	internal bool Nulled => nullEnds > 0;

	/// <summary>How much foam weighs it down, from 0 to 1. Whatever it does takes it longer.</summary>
	internal float Burden { get; set; }

	TimeUntil stuckEnds, dazeEnds, nullEnds, lureEnds, dazeAgain;
	GameObject lure;

	internal static bool IsPower( Move move ) => move.Kind is MoveKind.Shift or MoveKind.Shoot or MoveKind.Blast or MoveKind.Throw or MoveKind.Lift or MoveKind.Raise or MoveKind.Control or MoveKind.Spawn or MoveKind.Escape or MoveKind.Call;

	/// <summary>Host only.</summary>
	internal void Stick( float lasts )
	{
		if ( !Ready || dying || Playable )
			return;
		Reveal();
		stuckEnds = lasts;
		Hold();
		Stuck = true;
	}

	/// <summary>Host only.</summary>
	internal void Daze( float lasts )
	{
		// Those made of it don't mind
		if ( !Ready || dying || Playable || !dazeAgain || KindId.Contains( "voltaic" ) )
			return;
		Hold();
		// It twitches for as long as it takes to get over that
		if ( Kind.Rig.Stunned is { } twitches && !Stuck && !Airborne )
		{
			lasts = Assets.Rig.LengthOf( twitches );
			Do( twitches );
		}
		dazeEnds = lasts;
		dazeAgain = lasts + 3;
		Dazed = true;
	}

	void Hold()
	{
		if ( Action is not null && !Airborne )
			Do( null );
		Movement?.Stop();
		EndCurrentSchedule();
	}

	/// <summary>Keeps it from doing anything special for a while. Host only.</summary>
	internal void Null( float lasts )
	{
		if ( dying )
			return;
		Reveal();
		if ( nullEnds )
			Suffer( "NullWaved", 3 );
		nullEnds = lasts;
		Shielded = false;
		Veiled = false;
	}

	/// <summary>Has it go and see what that is, whatever else it's after. Host only.</summary>
	internal void Attract( GameObject to, float lasts )
	{
		if ( dying || Playable || Kind.Gait == Gait.Still )
			return;
		bool news = lure != to || lureEnds;
		(lure, lureEnds) = (to, lasts);
		if ( !news )
			return;
		Reveal();
		if ( Action is null )
			EndCurrentSchedule();
	}

	BaseSchedule Lured()
	{
		if ( !lure.IsValid() || lureEnds )
			return null;
		var go = GetSchedule<TyphonLuredSchedule>();
		go.To = lure;
		return go;
	}

	void UpdateHeld()
	{
		if ( Stuck && (stuckEnds || dying) )
		{
			Stuck = false;
			// All of it bursts off at once
			if ( !dying && !Airborne )
				Do( Kind.Rig.BreaksOut );
		}
		else if ( Stuck && !Airborne && Kind.Rig.Glooed.Length > 0 && !Kind.Rig.Glooed.Contains( current ) )
			Do( Game.Random.FromArray( Kind.Rig.Glooed ) );
		if ( Dazed && (dazeEnds || dying) )
		{
			Dazed = false;
			if ( !dying && current is not null && current == Kind.Rig.Stunned )
				Do( null );
		}
		if ( (Stuck || Dazed) && !Airborne )
			Movement?.Stop();
	}

	void OnHeld( bool before, bool after )
	{
		if ( !after || !Dazed )
			return;
		TyphonGlitch.Shake( this, 1, 1.5f );
		if ( Effects.IsValid() && TyphonDress.On( Kind, "Stunned" ) is { } sparks )
			Effects.Show( sparks, 0, 4, () => IsValid && Dazed && !dying );
	}
}

/// <summary>Goes to where something calls it, and stays there for as long as that does.</summary>
public sealed class TyphonLuredSchedule : BaseSchedule
{
	public GameObject To { get; set; }
	public override int Priority => 35;
	public override bool Interruptible => false;

	protected override void OnStart()
	{
		var to = To;
		var npc = (Typhon)Npc;
		if ( to.IsValid() && (npc.WorldPosition - to.WorldPosition).WithZ( 0 ).Length > 2.2f * Space.Metre )
			AddTask( new TyphonGoTask( () => to.IsValid() ? to.WorldPosition : null, 1.6f, true ) { Longest = 4, Gives = true } );
		else
			AddTask( new WaitTask( 0.4f ) );
	}
}
