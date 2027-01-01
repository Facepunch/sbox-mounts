using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;
using Sandbox.Npcs.Schedules;

namespace Prey;

/// <summary>
/// One of the Typhon. It roams, goes after people it sees, and does to them what its <see cref="TyphonKind"/> can. The
/// host decides everything; the others show it.
/// </summary>
[Title( "Typhon" ), Category( "Prey" ), Icon( "pest_control" )]
public sealed partial class Typhon : BaseNpc
{
	/// <summary>Which one it is, such as "mimic".</summary>
	[Property, Sync( SyncFlags.FromHost )] public string KindId { get; set; }

	/// <summary>What it's doing, or null when it's free to walk around.</summary>
	[Sync( SyncFlags.FromHost )] public string Action { get; private set; }

	/// <summary>Goes up with every new action, so that the same one twice counts as two.</summary>
	[Sync( SyncFlags.FromHost ), Change( nameof( OnActionChanged ) )] public int ActionCount { get; private set; }

	/// <summary>How far it wanders from where it is, in units.</summary>
	[Property] public float WanderRadius { get; set; } = 400;

	internal TyphonKind Kind => kind ??= TyphonKind.Get( KindId );
	internal TyphonAssets Assets { get; private set; }
	internal bool Ready => Assets is not null && animator is not null;
	internal bool Dying => dying;
	internal TyphonAnimator Shown => animator;

	/// <summary>The game's own effects on it, or null where they can't be shown.</summary>
	internal EffectPlayer Effects { get; private set; }
	bool deathShown;
	internal float Speed => speed;

	/// <summary>Whether it's after someone, looking for them, or minding its own business.</summary>
	[Sync( SyncFlags.FromHost )] public TyphonMood Mood { get; private set; }

	/// <summary>Whom its current move is aimed at. Host only.</summary>
	internal GameObject Target { get; private set; }

	/// <summary>Whoever let it loose, whom it leaves alone.</summary>
	internal GameObject Maker { get; set; }

	/// <summary>The player it was let loose by, if any, whom it leaves alone too.</summary>
	internal GameObject Friend { get; set; }

	internal Vector3 Middle => WorldPosition + Vector3.Up * Kind.Height * Space.Metre * 0.55f;

	TyphonKind kind;
	TyphonAnimator animator;
	Move current;
	float previousAge, speed, climbs;
	Vector3 heading;
	Vector3 previousPosition;
	bool dying, fallen;

	protected override void SetupRelationships()
	{
		base.SetupRelationships();
		SetRelationship( Factions.Player, Disposition.Hostile );
		SetRelationship( Factions.Citizen, Disposition.Hostile );
		SetRelationship( Factions.Ally, Disposition.Hostile );
		SetRelationship( Factions.Enemy, Disposition.Hostile );
	}

	/// <summary>Whoever is inside a Typhon that a player plays as is one of them.</summary>
	public override Relationship GetRelationship( GameObject entity )
		=> entity.IsValid() && (entity == Friend || entity.GetComponentInParent<TyphonSeat>() is not null || entity.GetComponent<TyphonThrall>() is not null) ? new Relationship( Disposition.Neutral, 0 ) : base.GetRelationship( entity );

	protected override void OnStart()
	{
		base.OnStart();
		previousPosition = WorldPosition;
		if ( Networking.IsHost )
		{
			Cling();
			BeginPowers();
		}
		_ = Load();
	}

	async Task Load()
	{
		if ( PreyGameMount.Current is not { } host || Kind is null )
			return;

		TyphonAssets assets;
		try
		{
			assets = await host.GetAssets( Kind );
		}
		catch ( Exception e )
		{
			Log.Warning( $"Couldn't load {Kind.Title}: {e.Message}" );
			return;
		}

		if ( !IsValid || !Renderer.IsValid() )
			return;

		Assets = assets;
		Renderer.Model = assets.Model;
		DressRagdoll();
		Renderer.UseAnimGraph = true;
		Renderer.Animation.Graph = assets.Rig.Graph;
		animator = new TyphonAnimator( assets.Rig, Renderer );
		if ( Renderer.SceneObject is { } shown && shown.IsValid() )
			shown.RenderingEnabled = true;
		// What it makes of people is to be there at once
		if ( !Application.IsDedicatedServer && Kind.Moves.Any( x => x.Kind == MoveKind.Raise ) )
			_ = host.GetAssets( TyphonKind.Get( "phantom" ) );
		TyphonRemains.Prepare( Kind );
		TyphonInk.Prepare();
		DressEffects();
		TyphonEffects.AddAura( this );
		TyphonGlitch.Add( this );
		TyphonLegs.Add( this );
		TyphonSounds.Add( this );
		if ( Networking.IsHost && !Playable )
			_ = Learn( host );
		if ( Action is not null )
			OnActionChanged( 0, ActionCount );
		OnShielded( false, Shielded );
		OnCharged( 0, Charged );
		if ( Burning )
			OnBurning( false, true );
		if ( Primed )
			OnPrimed( false, true );
		OnVeiled( false, Veiled );
		if ( Changed && sinceBorn < 6 )
			Fade( true, 0.8f );
		if ( Fleeting )
			Renderer.Tint = new Color( 0.45f, 0.4f, 0.75f );
		if ( Networking.IsHost && Opening is { } opening && !dying )
		{
			Opening = null;
			Do( opening );
			EndCurrentSchedule();
			if ( Drops )
				Throw( Vector3.Down * 20 );
		}
	}

	void DressEffects()
	{
		Effects = EffectPlayer.For( this, Kind, Renderer, () => Disguise is null && !Veiled && Health > 0 && !dying, () => Middle, TyphonDress.All( Kind ) );
		if ( Effects is null )
			return;
		foreach ( var set in TyphonDress.Always( Kind ) )
			Effects.Wear( set );
		// One that falls right away isn't seen to die by anything else
		Effects.Leaving = () =>
		{
			if ( Health <= 0 )
				ShowDeath( Lasered );
		};
	}

	/// <summary>It's about to be gone. All machines hear of that while it's still there.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Fall( bool laser )
	{
		ShowDeath( laser );
		TyphonGlitch.End( this );
		if ( Renderer.IsValid() )
			Renderer.Enabled = false;
	}

	/// <summary>What comes of it as it dies. Once, on every machine.</summary>
	/// <param name="laser">Of a Q-Beam.</param>
	void ShowDeath( bool laser )
	{
		if ( deathShown || Fleeting )
			return;
		if ( Effects.IsValid() )
		{
			Effects.Shed();
			if ( TyphonDress.Death( Kind ) is { } set )
				Effects.Show( set, 0, 4 );
			if ( laser && TyphonDress.On( Kind, "LaserDeath" ) is { } flash )
				Effects.Show( flash, 0, 2 );
		}
		deathShown = true;
		// What bursts is gone before it's heard of
		if ( this.IsValid() )
			TyphonRemains.Leave( this, WorldRotation.Forward * speed );
	}

	/// <summary>Begins a move, or ends the one it's in. Host only.</summary>
	internal bool Do( Move move, GameObject target = null )
	{
		if ( move is not null && !Ready )
			return false;

		if ( Holds is not null && move?.Kind != MoveKind.Hold )
			Holds = null;
		if ( Kind.Darts )
			Darted( move );
		if ( move?.Kind != MoveKind.Wall )
			IsOnWall = false;
		if ( Meal is not null )
			EndFeed();
		Target = target;
		Action = move?.Name;
		ActionCount++;
		if ( move is { Rest: > 0 } )
			rested[move.Name] = Time.Now + move.Rest * (Playable ? PilotRest : Game.Random.Float( 0.85f, 1.3f ));
		if ( move is not null && (move.Kind == MoveKind.Wall || target.IsValid() || Pilot is not null && move.Kind != MoveKind.Show) )
			Begin( move, target );
		return true;
	}

	readonly Dictionary<string, float> rested = new();
	internal bool Rested( Move move ) => rested.GetValueOrDefault( move.Name ) <= Time.Now;

	TimeSince sinceAction, sinceBorn;

	void OnActionChanged( int before, int after )
	{
		current = Kind?.Find( Action );
		previousAge = 0;
		sinceAction = 0;
		hitsDone = 0;
		struck.Clear();
		animator?.Play( current );
		if ( current is not null )
			TyphonEffects.Begin( this, current );
		// What has just come of a body gathers as it gets up
		if ( Ready && sinceBorn < 2 && Kind.Rig.Risings?.Contains( current ) == true )
			Fade( true, 1.4f );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		// Now that the engine has found its body, and not before
		if ( bornInOthers && IsValid )
		{
			bornInOthers = false;
			Pin( true );
		}
		if ( !IsValid || !Ready || fallen )
			return;

		if ( !deathShown && (dying || Health <= 0) )
			ShowDeath( Lasered );
		if ( Kind.Suicidal && !deathShown && Effects.IsValid() )
		{
			bool awake = Mood != default;
			Effects.Shed( awake ? TyphonDress.Asleep : TyphonDress.Awake );
			Effects.Wear( awake ? TyphonDress.Awake : TyphonDress.Asleep );
		}
		float delta = Time.Delta;
		animator.Stance = Crouched ? 1 : 0;
		if ( delta > 0 )
		{
			// Where it really went, however it got there
			float went = (WorldPosition - previousPosition).WithZ( 0 ).Length / delta;
			speed = MathX.Lerp( speed, went < 1500 ? went : 0, Math.Clamp( delta * 10, 0, 1 ) );
			if ( went is > 1 and < 1500 )
				heading = Vector3.Lerp( heading, WorldRotation.Inverse * (WorldPosition - previousPosition).WithZ( 0 ) / delta, Math.Clamp( delta * 14, 0, 1 ) );
			float rose = (WorldPosition.z - previousPosition.z) / delta;
			climbs = MathX.Lerp( climbs, MathF.Abs( rose ) < 2500 ? rose : 0, Math.Clamp( delta * 20, 0, 1 ) );
			previousPosition = WorldPosition;
		}
		if ( Networking.IsHost && !Playable )
		{
			InAir = Airborne;
			// Nobody looks about them while they fall
			if ( InAir && !pinned && current is { Kind: MoveKind.Show } idles && Kind.Rig.Fidgets?.Contains( idles ) == true )
				Do( null );
		}

		if ( Playable && Networking.IsHost )
			Steer( Math.Min( delta, 0.05f ) );
		// It may just have burst
		if ( !IsValid || fallen )
			return;
		if ( Stuck ? Kind.Rig.Glooed.Contains( current ) : Disguise is null && (!Dazed || current is not null && current == Kind.Rig.Stunned) )
		{
			animator.Fly( Aloft, Limp, climbs, speed, delta );
			animator.Update( current is { Lies: > 0 } lying && sinceAction < lying.Lies ? 0 : delta * (1 - 0.45f * Burden), Airborne ? speed * 0.3f : speed, Kind.Rig.AllWays && !Airborne && heading.Length > 20 ? MathF.Atan2( heading.y, heading.x ).RadianToDegree() : 0 );
		}
		if ( Playable )
			UpdateView();
		UpdateShell();
		UpdateFade();
		UpdateShield();
		UpdateHeat();
		UpdateHeldPlayer();
		if ( Networking.IsHost )
		{
			UpdateMood();
			UpdatePowers();
			UpdateHeld();
			UpdateBurning();
			UpdateLanding();
			// It may just have been no more than smoke
			if ( !IsValid )
				return;
		}
		if ( Networking.IsHost && (pinned || current is not null) )
			Pin( Opening is not null || !dying && (Meal is not null || current is { Kind: MoveKind.Climb or MoveKind.Hold or MoveKind.Wall } || current is not null && TyphonDress.Splits( current )) );
		if ( Networking.IsHost && current is not null && !Stuck && !Dazed )
			Act( delta );
		// It may just have died, and be a corpse now
		if ( IsValid && !fallen )
			previousAge = animator.Age;
	}

	/// <summary>The engine makes an NPC's ragdoll along with it, which is before this one has its model.</summary>
	void DressRagdoll()
	{
		foreach ( var ragdoll in Renderer.GetComponents<ModelPhysics>( true ) )
			ragdoll.Model = Renderer.Model;
	}

	protected override BaseSchedule SelectSchedule()
	{
		if ( !Ready || dying || Playable )
			return GetSchedule<TyphonRestSchedule>();
		if ( Stuck || Dazed )
			return GetSchedule<TyphonRestSchedule>();
		if ( Action is not null )
			return GetSchedule<TyphonMoveSchedule>();

		if ( Panic() is { } panic )
			return panic;
		if ( Escape() is { } escape )
			return escape;
		if ( Lured() is { } lured )
			return lured;
		if ( Disguise is not null )
			return GetSchedule<TyphonLurkSchedule>();

		var target = FindTarget();
		if ( Errand( target ) is { } errand )
			return errand;
		if ( target is not null )
		{
			var fight = GetSchedule<TyphonFightSchedule>();
			fight.Target = target;
			return fight;
		}

		if ( Kind.Gait == Gait.Still )
			return GetSchedule<TyphonRestSchedule>();
		if ( Kind.Darts )
			return GetSchedule<TyphonProwlSchedule>();
		if ( Idles() is { } show )
		{
			var idle = GetSchedule<TyphonIdleSchedule>();
			idle.Move = show;
			return idle;
		}
		var wander = GetSchedule<WanderSchedule>();
		wander.Radius = WanderRadius;
		return wander;
	}

	GameObject grudge;
	TimeUntil grudgeEnds;

	/// <summary>Whom to go after: someone it sees, or whoever hurt it or it was after a moment ago.</summary>
	GameObject FindTarget()
	{
		if ( Senses.IsValid() && (Senses.FindBestTarget() ?? Senses.FindNearestVisible( Disposition.Hostile )) is { } seen && seen.IsValid() )
		{
			grudge = seen;
			grudgeEnds = 6;
			return seen;
		}
		return grudge.IsValid() && !grudgeEnds && IsLiveTarget( grudge ) && grudge.GetComponent<TyphonThrall>() is null ? grudge : null;
	}

	/// <summary>Has it know of someone it can't see, such as whom a Weaver sends its cystoids after.</summary>
	internal void Send( GameObject target )
	{
		grudge = target;
		grudgeEnds = 12;
	}

	TimeSince lastFight = 100;

	void UpdateMood()
	{
		if ( Playable ? Action is not null && current.Kind != MoveKind.Show : ActiveSchedule is TyphonFightSchedule || Action is not null && Target.IsValid() )
			lastFight = 0;
		var before = Mood;
		Mood = lastFight < (Playable ? 6 : 1.5f) ? TyphonMood.Combat : lastFight < 14 && !Playable ? TyphonMood.Search : TyphonMood.Idle;
		if ( !Playable )
			Talk( before );
	}

	/// <summary>Has it be heard, on every machine, as it's hurt or dies.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Cry( bool dies )
	{
		if ( !dies )
			TyphonGlitch.Shake( this, 1, 0.22f );
		if ( GetComponent<TyphonSounds>() is not { } sounds )
			return;
		if ( dies )
			sounds.Die();
		else
			sounds.Hurt();
	}

	TimeUntil cryAgain;

	readonly HashSet<GameObject> noticed = new();

	/// <summary>Whether this is the first it has seen of someone.</summary>
	internal bool Notices( GameObject target ) => noticed.Add( target );

	float recentDamage;
	TimeSince lastHit;
	TimeUntil steady;

	protected override void OnDamaged( IDamageable.DamageEvent e )
	{
		base.OnDamaged( e );
		if ( e.AcceptedDamage > 0 )
		{
			BleedFrom( e );
			Lasered = e.DamageInfo?.Tags.Has( "laser" ) == true;
		}
		if ( !Ready || dying || Health <= 0 )
			return;
		// It's only its own fire, which it knows about
		if ( e.DamageInfo?.Tags.Has( Embers ) == true )
		{
			if ( cryAgain )
			{
				cryAgain = Game.Random.Float( 1, 2 );
				Cry( false );
			}
			return;
		}

		if ( e.Instigator is { } by && by.IsValid() )
		{
			// Whoever is inside a Typhon is that Typhon
			var typhon = by.GetComponentInParent<Typhon>();
			if ( typhon is null || typhon.Playable && typhon != this )
			{
				bool news = FindTarget() is null;
				grudge = typhon?.GameObject ?? by;
				grudgeEnds = 10;
				// It doesn't finish its stroll first
				if ( news && Action is null )
					EndCurrentSchedule();
			}
		}

		Reveal();
		if ( e.DamageInfo?.Tags.Has( "shock" ) == true )
			Daze( 4 );
		if ( e.DamageInfo?.Tags.Has( "burn" ) == true && e.DamageInfo?.Tags.Has( "laser" ) != true )
			Kindle( e.Instigator );
		// The shield had it
		if ( e.AcceptedDamage <= 0 )
		{
			if ( e.Instigator.IsValid() )
				Reacts( 0, e.Instigator );
			return;
		}
		if ( IsNest && !Playable )
			Prime( e.Instigator );
		if ( Kind.Unseen )
			ShowHurt( e.AcceptedDamage );
		if ( cryAgain )
		{
			cryAgain = 0.7f;
			Cry( false );
		}
		recentDamage = lastHit > 1.5f ? e.AcceptedDamage : recentDamage + e.AcceptedDamage;
		lastHit = 0;
		if ( Holds is not null )
		{
			loosened += e.AcceptedDamage;
			return;
		}
		if ( Reacts( e.AcceptedDamage, e.Instigator ) || Airborne || current?.Kind == MoveKind.Climb || ShiftsAway( e.AcceptedDamage ) || !steady )
			return;

		// Enough at once and it reels, whatever it was doing. Less makes it flinch, if it isn't busy
		var staggers = Kind.Rig.Staggers;
		if ( staggers.Length > 0 && recentDamage >= MathF.Max( MaxHealth * 0.22f, 20 ) )
		{
			recentDamage = 0;
			steady = Game.Random.Float( 3.5f, 6 );
			Interrupt( Game.Random.FromArray( staggers ) );
		}
		else if ( Kind.Darts && !Playable && Game.Random.Float() < 0.375f && current?.Kind is null or MoveKind.Aside or MoveKind.Show && Slip( "dodge_back", "dodge_left", "dodge_back_b" ) is { } dodge )
		{
			steady = Game.Random.Float( 1, 2 );
			Interrupt( dodge );
		}
		else if ( Kind.Rig.Flinches.Length > 0 && Action is null && Game.Random.Float() < 0.3f )
		{
			steady = Game.Random.Float( 1.5f, 3 );
			Interrupt( Game.Random.FromArray( Kind.Rig.Flinches ) );
		}
	}

	void Interrupt( Move move )
	{
		Movement?.Stop();
		Do( move );
		EndCurrentSchedule();
	}

	protected override bool BeginDeathSequence( IDamageable.DeathEvent death )
	{
		Pin( false );
		// What was in it comes out, whatever broke it
		SpillAll();
		dying = true;
		Reveal();
		Veiled = false;
		if ( !Fleeting )
			Cry( true );
		LetPilotGo();
		// Nothing's left of it to see dying, or to lie there
		return false;
	}

	protected override GameObject CreateRagdoll() => null;

	void LetPilotGo()
	{
		if ( Pilot is { } pilot )
			Chair.Eject( pilot );
	}

	protected override void OnDeath( IDamageable.DeathEvent e )
	{
		if ( Fleeting )
			TyphonEffects.Vanish( this );
		else if ( Kind.Bursts )
			TyphonEffects.Burst( this );
		else
			Fall( Lasered );
		if ( Kind.Suicidal && !burst )
			Explode( Kind.Moves[0], Middle, null );
		base.OnDeath( e );
	}
}
