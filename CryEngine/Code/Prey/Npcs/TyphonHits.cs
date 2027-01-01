using System;
using System.Linq;
using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;

namespace Prey;

/// <summary>
/// What's seen of a Typhon as it's hurt: ink that sprays from where it's hit and stays on the walls, fire that it runs about in,
/// and what the game's weapons leave on it. The host decides, everyone shows it.
/// </summary>
public sealed partial class Typhon
{
	/// <summary>It's on fire.</summary>
	[Sync( SyncFlags.FromHost ), Change( nameof( OnBurning ) )] public bool Burning { get; private set; }

	/// <summary>A Q-Beam had it.</summary>
	[Sync( SyncFlags.FromHost )] public bool Lasered { get; private set; }

	/// <summary>Damage that comes of being on fire already.</summary>
	internal const string Embers = "embers";
	const float BurnsFor = 6, BurnsMost = 1.2f;

	TimeUntil burnEnds, nextBurn, panicEnds, bleedAgain;
	GameObject burnedBy;

	/// <summary>Those that are made of fire or of nothing much don't burn.</summary>
	bool CanBurn => Kind.Aura != Aura.Fire && Kind.Gait != Gait.Still && !Kind.Bursts && !Fleeting;

	/// <summary>The large ones fight on, whatever happens to them.</summary>
	bool Panics => Kind.Mimics || Kind.Rig == Rig.Phantom || Kind.Rig == Rig.Poltergeist || Kind.Rig == Rig.Weaver;

	/// <summary>Sets it on fire. Host only.</summary>
	internal void Kindle( GameObject by )
	{
		// Mimics that a Thermal has set alight like it that way
		if ( !Ready || dying || Stuck || !CanBurn || Charge == Aura.Fire )
			return;
		Reveal();
		burnedBy = by;
		burnEnds = BurnsFor;
		if ( Burning )
			return;
		Burning = true;
		nextBurn = 0.5f;
		if ( Panics )
			Frighten( 3.5f );
	}

	/// <summary>It runs from whatever that is, for a while. Host only.</summary>
	internal void Frighten( float lasts )
	{
		if ( !Ready || dying || Playable || Kind.Gait == Gait.Still )
			return;
		panicEnds = lasts;
		if ( Action is null || current?.Kind == MoveKind.Show && !Kind.Rig.Staggers.Contains( current ) )
		{
			if ( Action is not null )
				Do( null );
			EndCurrentSchedule();
		}
	}

	BaseSchedule Panic()
	{
		if ( panicEnds || Airborne )
			return null;
		var run = GetSchedule<TyphonPanicSchedule>();
		run.From = burnedBy.IsValid() ? burnedBy : grudge;
		return run;
	}

	void UpdateBurning()
	{
		if ( !Burning )
			return;
		// Foam puts it out
		if ( burnEnds || dying || Stuck )
		{
			Burning = false;
			return;
		}
		if ( !nextBurn )
			return;
		nextBurn = 0.5f;
		var by = burnedBy.IsValid() ? burnedBy : null;
		((IDamageable)this).OnDamage( new DamageInfo( BurnsMost, by, null ) { Position = Middle, Tags = new TagSet { "burn", Embers } } );
	}

	void OnBurning( bool before, bool after )
	{
		if ( !Ready )
			return;
		if ( TyphonDress.On( Kind, "DamageFire" ) is { } fire && Effects.IsValid() )
		{
			if ( after )
				Effects.Wear( fire );
			else
				Effects.Shed( fire );
		}
		if ( GetComponent<TyphonSounds>() is not { } sounds )
			return;
		if ( after )
			sounds.Say( Burns );
		else
			sounds.Hush( Burns );
	}


	/// <summary>Shows one of the effects that the game has for each of them, by the last part of its name.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal void Suffer( string what, float lasts )
	{
		if ( Ready && Effects.IsValid() && TyphonDress.On( Kind, what ) is { } set )
			Effects.Show( set, 0, lasts, () => IsValid && !dying );
	}

	// ---- Ink

	/// <summary>Where it's been hit just now, and from where. Host only.</summary>
	void BleedFrom( IDamageable.DamageEvent e )
	{
		if ( !bleedAgain || Fleeting || Veiled || Disguise is not null || e.DamageInfo is not { } info || info.Tags.Has( Embers ) || info.Tags.Has( "laser" ) )
			return;
		bleedAgain = 0.06f;
		var at = info.Position;
		// Some don't say where
		float size = Kind.Height * Space.Metre;
		if ( at.Distance( Middle ) > size * 1.5f )
			at = Middle;
		var from = info.Origin != Vector3.Zero ? info.Origin : e.Instigator.IsValid() ? e.Instigator.WorldPosition + Vector3.Up * 50 : at + Vector3.Up * 50;
		Bleed( at, (at - from).Normal, Math.Clamp( e.AcceptedDamage / 20, 0.35f, 1.6f ) );
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	void Bleed( Vector3 at, Vector3 along, float hard )
	{
		if ( Application.IsDedicatedServer || Scene.Camera is not { } camera || camera.WorldPosition.Distance( at ) > 45 * Space.Metre )
			return;
		if ( along.Length < 0.5f )
			along = Vector3.Down;
		// It comes back out at whoever did it
		if ( EffectPlayer.At( Scene, new Transform( at, Rotation.LookAt( -along ) ), null, 2, MathX.Lerp( 0.7f, 1.2f, Math.Clamp( hard, 0, 1 ) ), hard > 0.9f ? TyphonDress.Gushes : TyphonDress.Bleeds ) is null )
			TyphonEffects.Emit( TyphonInk.Spot( Scene, at, 2 ), new TyphonEffects.Layer( TyphonEffects.Smoke, new Color( 0.015f, 0.015f, 0.02f ), 0.95f ) { Burst = 14, Rate = 0, Life = 0.5f, Size = 9, Radius = 4, Speed = 120, Rise = -200 } );
		if ( Game.Random.Float() < 0.35f + hard * 0.5f )
			TyphonInk.Splash( Scene, at, along, MathX.Lerp( 12, 30, Math.Clamp( hard, 0, 1 ) ) );
	}
}

/// <summary>Runs about without any aim, on fire or in fear.</summary>
public sealed class TyphonPanicSchedule : BaseSchedule
{
	public GameObject From { get; set; }
	public override int Priority => 38;
	public override bool Interruptible => false;

	protected override void OnStart()
	{
		var npc = (Typhon)Npc;
		var from = From;
		float near = float.MaxValue;
		Vector3? best = null;
		for ( int i = 0; i < 8; i++ )
		{
			if ( npc.Scene.NavMesh?.GetRandomPoint( npc.WorldPosition, 9 * Space.Metre ) is not { } spot || spot.Distance( npc.WorldPosition ) < 2 * Space.Metre )
				continue;
			// Rather not towards what it runs from
			float bad = from.IsValid() ? -spot.Distance( from.WorldPosition ) * Game.Random.Float( 0.4f, 1 ) : Game.Random.Float();
			if ( bad < near )
				(near, best) = (bad, spot);
		}
		if ( best is { } to )
			AddTask( new TyphonGoTask( () => to, 1, true ) { Longest = 1.6f, Gives = true } );
		else
			AddTask( new Sandbox.Npcs.Tasks.WaitTask( 0.3f ) );
	}
}
