using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;

namespace Prey;

/// <summary>What's seen of someone as they're hurt, on fire, struck with fear or not themselves: the game's own effects for it.</summary>
public sealed partial class Person
{
	/// <summary>They're on fire.</summary>
	[Sync( SyncFlags.FromHost ), Change( nameof( OnBurning ) )] public bool Burning { get; private set; }

	internal EffectPlayer Effects { get; private set; }

	const string Fire = "Human_DamageFire", Corrupted = "Human_Corrupted";
	internal const string Stunning = "Human_Stunned", Nulled = "Human_NullWaved", Feared = "Human_Fear", HeadBurst = "Human_HeadExplode", LaserDeath = "Human_LaserDeath", Backlash = "Human_Kinetic_Blacklash", Shocked = "Human_Psychoshock_Impact";
	static readonly string[] sets = { Fire, Corrupted, Stunning, Nulled, Feared, HeadBurst, LaserDeath, Backlash, Shocked };

	const float BurnsFor = 5, BurnsMost = 0.8f;

	TimeUntil burnEnds, nextBurn, panicEnds;
	GameObject panicFrom;
	bool corrupted;

	void PrepareHurts()
	{
		Effects = EffectPlayer.For( this, Who, Renderer, () => Health > 0, () => Middle, sets );
		if ( Burning )
			OnBurning( false, true );
	}

	/// <summary>Shows one of the game's sets on them, for everyone.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal void Suffer( string set, float lasts )
	{
		if ( Ready && Effects.IsValid() )
			Effects.Show( set, 0, lasts, () => IsValid );
	}

	/// <summary>Sets them on fire. Host only.</summary>
	void Kindle( GameObject by )
	{
		if ( !Ready || Health <= 0 || Stuck )
			return;
		burnEnds = BurnsFor;
		if ( Burning )
			return;
		Burning = true;
		nextBurn = 0.5f;
		if ( !IsTaken )
			Panic( by, 3.5f );
	}

	/// <summary>Struck with fear, which has those with a gun run as well. Host only.</summary>
	internal void Terrify( GameObject by, float lasts )
	{
		if ( !Ready || Health <= 0 || IsTaken || Stuck )
			return;
		Suffer( Feared, lasts );
		Panic( by, lasts );
	}

	void Panic( GameObject from, float lasts )
	{
		panicFrom = from;
		panicEnds = lasts;
		if ( Action is not null && Action != "stunned" )
			Do( (Move)null );
		EndCurrentSchedule();
	}

	bool Panics => !panicEnds && !IsTaken;

	BaseSchedule RunWild()
	{
		if ( !Panics )
			return null;
		var run = GetSchedule<PersonPanicSchedule>();
		run.From = panicFrom;
		return run;
	}

	void UpdateBurning()
	{
		if ( !Burning )
			return;
		// Foam puts them out
		if ( burnEnds || Stuck )
		{
			Burning = false;
			return;
		}
		if ( !nextBurn )
			return;
		nextBurn = 0.5f;
		var by = panicFrom.IsValid() ? panicFrom : null;
		((IDamageable)this).OnDamage( new DamageInfo( BurnsMost, by, null ) { Position = Middle, Tags = new TagSet { "burn", Typhon.Embers } } );
	}

	void OnBurning( bool before, bool after )
	{
		if ( !Ready || !Effects.IsValid() )
			return;
		if ( after )
			Effects.Wear( Fire );
		else
			Effects.Shed( Fire );
	}

	/// <summary>On every machine.</summary>
	void ShowMind()
	{
		if ( IsTaken == corrupted || !Effects.IsValid() )
			return;
		corrupted = IsTaken;
		if ( corrupted )
			Effects.Wear( Corrupted );
		else
			Effects.Shed( Corrupted );
	}
}

/// <summary>Runs about without any aim, on fire or out of their mind with fear.</summary>
public sealed class PersonPanicSchedule : BaseSchedule
{
	public GameObject From { get; set; }
	public override int Priority => 42;
	public override bool Interruptible => false;

	protected override void OnStart()
	{
		if ( Npc.Movement is not { } movement )
			return;
		var here = Npc.WorldPosition;
		Vector3? best = null;
		float most = float.MinValue;
		for ( int i = 0; i < 8; i++ )
		{
			if ( movement.ProjectPoint( here + Rotation.FromYaw( Game.Random.Float( 360 ) ).Forward * Game.Random.Float( 130, 420 ) ) is not { } to || to.Distance( here ) < 60 )
				continue;
			float worth = (From.IsValid() ? to.Distance( From.WorldPosition ) : 0) + Game.Random.Float( 150 );
			if ( worth > most )
				(best, most) = (to, worth);
		}
		if ( best is { } spot )
			AddTask( new Sandbox.Npcs.Tasks.MoveToTask( spot, 30 ) { Speed = movement.RunSpeed } );
		else
			AddTask( new Sandbox.Npcs.Tasks.WaitTask( 0.3f ) );
	}
}
