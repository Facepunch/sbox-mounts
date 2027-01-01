using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;

namespace Prey;

/// <summary>How much of a robot is left.</summary>
public enum RobotStage { Whole, Damaged, Disabled, Wrecked }

/// <summary>The color of its lens, which says whose side it's on.</summary>
public enum RobotLens { None, Blue, Green, Red, Orange }

/// <summary>
/// One of the game's robots: an operator or a turret. What each can do is for its <see cref="RobotKind"/> to say. The
/// host decides everything; the others show it.
/// </summary>
public abstract class Robot : BaseNpc, Component.IPressable
{
	/// <summary>Which one it is, such as "medical". A Technopath makes another of it.</summary>
	[Property, Sync( SyncFlags.FromHost )] public string KindId { get; set; }

	/// <summary>The game's own effects on it, or null where they can't be shown.</summary>
	internal EffectPlayer Effects { get; private set; }

	/// <summary>What it's doing, or null when it's free to get about.</summary>
	[Sync( SyncFlags.FromHost )] public string Action { get; private set; }

	/// <summary>Goes up with every new action, so that the same one twice counts as two.</summary>
	[Sync( SyncFlags.FromHost ), Change( nameof( OnActionChanged ) )] public int ActionCount { get; private set; }

	[Sync( SyncFlags.FromHost )] public RobotStage Stage { get; private set; }
	[Sync( SyncFlags.FromHost )] public RobotLens Lens { get; private set; }

	/// <summary>Whether it's after someone, looking for them, or minding its own business.</summary>
	[Sync( SyncFlags.FromHost )] public TyphonMood Mood { get; private protected set; }

	/// <summary>A player has made it theirs.</summary>
	[Sync( SyncFlags.FromHost )] public bool Hacked { get; private protected set; }

	/// <summary>Electricity has got into it.</summary>
	[Sync( SyncFlags.FromHost )] public bool Stunned { get; private set; }

	/// <summary>The Technopath that has it, if any.</summary>
	[Sync( SyncFlags.FromHost )] public Typhon Master { get; private protected set; }

	/// <summary>Whether it's firing: a ray, a flame, or bullets. And at what place.</summary>
	[Sync( SyncFlags.FromHost )] public bool Firing { get; private protected set; }
	[Sync( SyncFlags.FromHost )] public Vector3 AimAt { get; private protected set; }

	/// <summary>It has the other one of its kind's two voices.</summary>
	[Sync( SyncFlags.FromHost )] public bool Twin { get; private set; }

	internal RobotKind Kind => kind?.Id == KindId ? kind : kind = RobotKind.Get( KindId );
	internal TyphonAssets Assets { get; private set; }
	internal bool Ready => Assets is not null && animator is not null;
	internal bool Dying => dying;
	internal TyphonAnimator Shown => animator;
	internal float Speed => speed;
	internal Vector3 Velocity { get; private set; }
	internal bool IsCorrupted => Faction == Factions.Monster;

	/// <summary>Whom its current move is aimed at. Host only.</summary>
	internal GameObject Target { get; private set; }

	internal virtual Vector3 Middle => WorldPosition + Vector3.Up * Kind.Height * Space.Metre * 0.5f;

	RobotKind kind;
	private protected TyphonAnimator animator;
	private protected Move current;
	private protected float previousAge;
	private protected bool dying, gone;
	RobotLines lines;
	float speed;
	Vector3 previousPosition;

	// ---- Whose side it's on

	private protected void TakeSide()
		=> Faction = Master.IsValid() || Kind.Side == RobotSide.Corrupted ? Factions.Monster : Hacked || Kind.Side == RobotSide.Friend ? Factions.Ally : Factions.Enemy;

	protected override void SetupRelationships()
	{
		base.SetupRelationships();
		if ( Faction == Factions.Enemy )
			SetRelationship( Factions.Monster, Disposition.Hostile );
	}

	public override Relationship GetRelationship( GameObject entity )
	{
		// Whoever is inside a Typhon that a player plays as is one of them
		if ( IsCorrupted && entity.IsValid() && (entity.GetComponentInParent<TyphonSeat>() is not null || Master.IsValid() && entity == Master.Pilot?.GameObject) )
			return new Relationship( Disposition.Neutral, 0 );
		return base.GetRelationship( entity );
	}

	/// <summary>Whether a Technopath could have it.</summary>
	internal bool CanBeTaken => Ready && !dying && Health > 0 && !IsCorrupted;

	/// <summary>A Technopath has got to it. Host only.</summary>
	internal virtual void Take( Typhon master )
	{
		Master = master;
		Hacked = false;
		// It's awake for that, whatever put it out before
		Stunned = false;
		steadyAgain = 2;
		Forget();
		TakeSide();
		Say( Bark.Taken, true );
	}

	// ---- Coming to be

	protected override void OnStart()
	{
		base.OnStart();
		previousPosition = WorldPosition;
		if ( Networking.IsHost )
			Twin = Game.Random.Float() < 0.5f;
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
		Effects = EffectPlayer.For( this, Kind, Renderer, () => Health > 0, () => Middle, RobotDress.All( Kind ) );
		RobotLooks.Add( this );
		RobotSounds.Add( this );
		if ( Action is not null )
			OnActionChanged( 0, ActionCount );
		if ( Networking.IsHost )
		{
			// Those that come together don't all begin to talk at once
			said[Bark.Wander] = Time.Now + Game.Random.Float( 4, 15 );
			lines = await host.GetLines();
		}
	}

	/// <summary>The engine makes an NPC's ragdoll along with it, which is before this one has its model.</summary>
	void DressRagdoll()
	{
		foreach ( var ragdoll in Renderer.GetComponents<ModelPhysics>( true ) )
			ragdoll.Model = Renderer.Model;
	}

	// ---- What it does

	readonly Dictionary<string, float> rested = new();
	internal bool Rested( Move move ) => rested.GetValueOrDefault( move.Name ) <= Time.Now;

	/// <summary>Begins a move, or ends the one it's in. Host only.</summary>
	internal bool Do( Move move, GameObject target = null )
	{
		if ( move is not null && !Ready )
			return false;

		Target = target;
		Firing = false;
		Action = move?.Name;
		ActionCount++;
		if ( move is { Rest: > 0 } )
			rested[move.Name] = Time.Now + move.Rest * Game.Random.Float( 0.85f, 1.3f );
		if ( move is not null )
			Begin( move );
		return true;
	}

	private protected virtual void Begin( Move move ) { }

	void OnActionChanged( int before, int after )
	{
		current = Kind?.Find( Action );
		previousAge = 0;
		animator?.Play( current );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !IsValid || !Ready || gone )
			return;

		float delta = Time.Delta;
		if ( delta > 0 )
		{
			// Where it really went, however it got there
			var went = (WorldPosition - previousPosition) / delta;
			Velocity = Vector3.Lerp( Velocity, went.Length < 1500 ? went : 0, Math.Clamp( delta * 8, 0, 1 ) );
			speed = Velocity.WithZ( 0 ).Length;
			previousPosition = WorldPosition;
		}

		if ( Networking.IsHost )
		{
			UpdateState();
			if ( !dying )
				Decide( Math.Min( delta, 0.1f ) );
			if ( !IsValid || gone )
				return;
		}
		Show( delta );
		if ( Networking.IsHost && current is not null )
			Act( Math.Min( delta, 0.1f ) );
		if ( IsValid && !gone )
			previousAge = animator.Age;
	}

	/// <summary>What it's about to do, other than by its schedule. Host only.</summary>
	private protected virtual void Decide( float delta ) { }

	/// <summary>Picks its animations to the moment. On every machine.</summary>
	private protected abstract void Show( float delta );

	/// <summary>Carries out the current move, and ends it once it's done. Host only.</summary>
	private protected virtual void Act( float delta )
	{
		if ( animator.Finished )
			Do( null );
	}

	void UpdateState()
	{
		Stage = Health <= 0 || dying ? Stage : Health < Kind.Disabled ? RobotStage.Disabled : Health < Kind.Damaged ? RobotStage.Damaged : RobotStage.Whole;
		Lens = LensNow();
		if ( Stunned && wakes )
		{
			Stunned = false;
			OnWake();
		}
		// It's only theirs for as long as they are there, unless it has become something else
		if ( !dying && Master is not null && (!Master.IsValid() || Master.Dying || Master.Health <= 0) )
		{
			Master = null;
			if ( Kind.Side != RobotSide.Corrupted )
			{
				Forget();
				TakeSide();
			}
		}
	}

	private protected virtual RobotLens LensNow()
		=> dying && Stage == RobotStage.Wrecked ? RobotLens.None : IsCorrupted ? RobotLens.Orange : Faction == Factions.Enemy ? RobotLens.Red : Hacked ? RobotLens.Green : RobotLens.Blue;

	// ---- Electricity

	TimeUntil wakes, steadyAgain;

	/// <summary>It's of no use to anyone for a while. Host only.</summary>
	internal void Stun( float lasts )
	{
		if ( !Ready || dying || Stunned || !steadyAgain )
			return;
		Stunned = true;
		wakes = lasts;
		steadyAgain = lasts + 4;
		OnStun();
	}

	private protected abstract void OnStun();
	private protected virtual void OnWake() { }
	internal abstract float StunLasts { get; }

	// ---- Whom it's after

	private protected GameObject grudge;
	private protected Vector3 lastSeenAt;
	private protected TimeUntil grudgeEnds;

	private protected void Forget()
	{
		grudge = null;
		grudgeEnds = 0;
	}

	/// <summary>Whom to go after: someone it sees, or whoever hurt it or it was after a moment ago.</summary>
	private protected GameObject FindTarget( float remembers = 5 )
	{
		if ( Senses.IsValid() && (Senses.FindBestTarget() ?? Senses.FindNearestVisible( Disposition.Hostile )) is { } seen && seen.IsValid() )
		{
			grudge = seen;
			grudgeEnds = remembers;
			lastSeenAt = seen.WorldPosition;
			return seen;
		}
		if ( grudge.IsValid() && !IsLiveTarget( grudge ) )
		{
			Say( Bark.Killed );
			Forget();
		}
		return grudge.IsValid() && !grudgeEnds && GetDisposition( grudge ) == Disposition.Hostile ? grudge : null;
	}

	/// <summary>Nothing solid is between it and someone.</summary>
	internal bool Sees( GameObject target )
	{
		var trace = Scene.Trace.Ray( WorldPosition + Vector3.Up * EyeHeight, Typhon.MiddleOf( target ) ).IgnoreGameObjectHierarchy( GameObject )
			.IgnoreGameObjectHierarchy( target ).WithoutTags( "trigger", "npc", "player" ).IgnoreDynamic().Run();
		return !trace.Hit;
	}

	/// <summary>How far off someone is, in metres.</summary>
	internal float DistanceTo( GameObject target )
	{
		var to = target.WorldPosition - WorldPosition;
		return MathF.Max( to.WithZ( 0 ).Length, MathF.Abs( to.z ) * 0.8f ) / Space.Metre;
	}

	// ---- Being hurt

	TimeUntil cryAgain;

	protected override void OnDamaged( IDamageable.DamageEvent e )
	{
		base.OnDamaged( e );
		if ( !Ready || dying || Health <= 0 )
			return;

		if ( e.DamageInfo?.Tags.Has( "shock" ) == true )
			Stun( StunLasts );
		GameObject by = null;
		if ( e.Instigator is { } instigator && instigator.IsValid() )
		{
			by = instigator.GetComponentInParent<Typhon>()?.GameObject ?? instigator;
			// Those on its side can do what they like to it
			if ( by != GameObject && GetDisposition( by ) == Disposition.Hostile )
			{
				grudge = by;
				grudgeEnds = 10;
				lastSeenAt = by.WorldPosition;
			}
		}
		if ( e.AcceptedDamage <= 0 )
			return;
		if ( cryAgain )
		{
			cryAgain = 0.5f;
			Cry( false );
			Say( Bark.Hurt );
		}
		OnHurt( e.AcceptedDamage, by );
	}

	/// <param name="by">Who did it, if anyone.</param>
	private protected virtual void OnHurt( float damage, GameObject by ) { }

	/// <summary>Has it be heard, on every machine, as it's hurt or dies.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	private protected void Cry( bool dies )
	{
		if ( GetComponent<RobotSounds>() is not { } sounds )
			return;
		if ( dies )
			sounds.Die();
		else
			sounds.Hurt();
		if ( !dies && !Kind.IsTurret && Effects.IsValid() )
			Effects.Show( RobotDress.OnHit, 0, 1, () => Health > 0 );
	}

	protected override GameObject CreateRagdoll()
	{
		Stage = RobotStage.Wrecked;
		RobotLooks.Wear( this, RobotStage.Wrecked );
		DressRagdoll();
		// Weavers find no use for these
		Tags.Add( "typhon" );
		return base.CreateRagdoll();
	}

	/// <summary>Goes off as it's destroyed, and hurts whoever is close. Host only.</summary>
	private protected void GoOff( float damage, float reach, float push, string sound )
	{
		var at = Middle;
		float radius = reach * Space.Metre;
		Stage = RobotStage.Wrecked;
		TyphonBurst.Make( Scene, at, radius * 0.5f, BurstLook.Fire, sound, Kind.IsTurret ? RobotDress.TurretBurst : RobotDress.Explosion );
		foreach ( var victim in Around( at, radius, true ).ToArray() )
		{
			float far = Math.Clamp( Typhon.MiddleOf( victim ).Distance( at ) / radius, 0, 1 );
			var away = (Typhon.MiddleOf( victim ) - at).Normal;
			Hurt( victim, damage * (1 - far * 0.7f), away );
			Push( victim, (away.WithZ( 0 ) + Vector3.Up * 0.4f) * push * Space.Metre );
		}
	}

	// ---- Harming others

	/// <summary>Everyone and everything around a point that could be hurt.</summary>
	/// <param name="all">Even those that it has nothing against.</param>
	private protected IEnumerable<GameObject> Around( Vector3 at, float radius, bool all )
	{
		var seen = new HashSet<GameObject>();
		foreach ( var found in Scene.FindInPhysics( new Sphere( at, radius ) ).ToArray() )
		{
			if ( WholeOf( found ) is { } whole && whole != GameObject && (all || Harms( whole )) && seen.Add( whole ) )
				yield return whole;
		}
	}

	/// <summary>Who a part belongs to that something hit, or null when it can't be hurt.</summary>
	internal static GameObject WholeOf( GameObject part )
	{
		if ( !part.IsValid() || part.GetComponentInParent<IDamageable>() is not Component hurt || !hurt.IsValid() )
			return null;
		return hurt.GetComponentInParent<Typhon>()?.GameObject ?? hurt.GetComponentInParent<PlayerController>()?.GameObject ?? hurt.GetComponentInParent<BaseNpc>()?.GameObject ?? hurt.GameObject;
	}

	/// <summary>It wouldn't hurt someone who's on its side, or on none.</summary>
	private protected bool Harms( GameObject other )
		=> other == Target || other.GetComponent<BaseNpc>() is null && other.GetComponent<PlayerController>() is null || GetDisposition( other ) == Disposition.Hostile;

	private protected void Hurt( GameObject target, float damage, Vector3 direction, string tag = null )
	{
		if ( !target.IsValid() || damage <= 0 )
			return;
		var info = new DamageInfo( damage, GameObject, null ) { Position = Typhon.MiddleOf( target ), Normal = direction };
		if ( tag is not null )
			info.Tags.Add( tag );
		(target.GetComponentInParent<IDamageable>() ?? target.GetComponentInChildren<IDamageable>())?.OnDamage( info );
	}

	/// <summary>Only a player's own machine can move them.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PushPlayer( PlayerController player, Vector3 velocity )
	{
		if ( player.IsValid() && !player.IsProxy && player.Body.IsValid() )
			player.Body.Velocity += velocity;
	}

	private protected void Push( GameObject target, Vector3 velocity )
	{
		if ( !target.IsValid() || velocity.Length < 20 )
			return;
		if ( target.GetComponent<PlayerController>() is { } player )
			PushPlayer( player, velocity );
		else if ( target.GetComponent<Typhon>() is { } typhon )
			typhon.Shove( velocity );
		else if ( target.GetComponent<Robot>() is { } robot )
			robot.Shove( velocity );
		else if ( target.GetComponent<BaseNpc>() is { } npc )
		{
			if ( velocity.Length > 150 )
				npc.Launch( velocity );
		}
		else if ( target.GetComponentInParent<Rigidbody>() is { } body && !body.IsProxy )
			body.Velocity += velocity * Math.Clamp( 80 / MathF.Max( body.Mass, 1 ), 0, 1.5f );
	}

	/// <summary>Is pushed itself.</summary>
	internal abstract void Shove( Vector3 velocity );

	internal Vector3 BonePosition( string bone )
		=> bone is not null && Renderer.IsValid() && Renderer.TryGetBoneTransform( bone, out var at ) ? at.Position : Middle + WorldRotation.Forward * Kind.Radius * Space.Metre;

	// ---- Speaking

	readonly Dictionary<Bark, float> said = new();

	/// <summary>When it may again say what it has to, which goes ahead of what it only says now and then.</summary>
	float answers;
	float quietUntil;

	/// <summary>Has it say something that suits, if it has anything to say to that. Host only.</summary>
	/// <param name="must">Whatever else it's just saying can wait.</param>
	internal bool Say( Bark bark, bool must = false )
	{
		if ( lines is null || (must ? answers : MathF.Max( quietUntil, said.GetValueOrDefault( bark ) )) > Time.Now )
			return false;
		// Someone who asks it something gets an answer, whoever else is talking
		if ( !(must && bark != Bark.Notice) && Conversation.Busy( this ) )
			return false;
		var able = lines.For( Kind, Twin, bark ).ToArray();
		if ( able.Length == 0 )
			return false;
		var rule = Game.Random.FromArray( able );
		said[bark] = Time.Now + MathF.Max( rule.Cooldown, 6 ) * Game.Random.Float( 1, 1.6f );
		if ( must )
			answers = Time.Now + 1;
		var words = Game.Random.FromArray( rule.Sounds );
		quietUntil = Conversation.Begin( this, lines.LengthOf( words ) );
		Speak( words );
		return true;
	}

	internal bool HasToSay( Bark bark ) => lines?.For( Kind, Twin, bark ).Any() == true;

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Speak( string sound ) => GetComponent<RobotSounds>()?.Speak( sound );

	// ---- Being used

	/// <summary>What someone can have it do, or null.</summary>
	private protected abstract IPressable.Tooltip? Offer( GameObject player );

	/// <summary>Someone has it do that. Host only.</summary>
	private protected abstract void Use( GameObject player );

	static GameObject PlayerOf( IPressable.Event e ) => e.Source.IsValid() ? e.Source.GetComponentInParent<PlayerController>()?.GameObject : null;

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => Ready && Health > 0 && PlayerOf( e ) is { } player ? Offer( player ) : null;
	bool IPressable.CanPress( IPressable.Event e ) => Ready && Health > 0 && PlayerOf( e ) is { } player && Offer( player ) is not null;

	bool IPressable.Press( IPressable.Event e )
	{
		if ( PlayerOf( e ) is { } player )
			Pressed( player );
		return true;
	}

	[Rpc.Host]
	void Pressed( GameObject player )
	{
		if ( Ready && !dying && Health > 0 && player.IsValid() && player.GetComponent<PlayerController>() is not null && DistanceTo( player ) < 5 && Offer( player ) is not null )
			Use( player );
	}

	/// <summary>Puts it right again. Host only.</summary>
	private protected void Mend()
	{
		Health = MaxHealth;
		Say( Bark.Repaired, true );
		TyphonBurst.Make( Scene, Middle, 30, BurstLook.Electric, "Play_Operator_Healthy_State", RobotDress.Surge );
	}
}

/// <summary>Gets at the health and the armor of s&amp;box's players, whose code a mount doesn't know.</summary>
internal static class RobotAid
{
	static Component PlayerOf( GameObject player ) => player.Components.GetAll( FindMode.EverythingInSelf ).FirstOrDefault( x => x.GetType().Name == "Player" );

	static float? Get( Component player, string property ) => player is null ? null : TypeLibrary.GetType( player.GetType() )?.GetProperty( property )?.GetValue( player ) as float?;

	static void Set( Component player, string property, float value )
	{
		try
		{
			TypeLibrary.GetType( player.GetType() )?.GetProperty( property )?.SetValue( player, value );
		}
		catch ( Exception )
		{
			// Another game's player, which has no such thing
		}
	}

	/// <summary>Whether there's anything to be done for someone.</summary>
	public static bool Needs( GameObject player, RobotHelp help )
	{
		var on = PlayerOf( player );
		bool hurt = Get( on, "Health" ) < Get( on, "MaxHealth" ), bare = Get( on, "Armour" ) < Get( on, "MaxArmour" );
		return help switch { RobotHelp.Health => hurt, RobotHelp.Suit => bare, RobotHelp.Both => hurt || bare, _ => false };
	}

	/// <summary>Host only.</summary>
	public static void Give( GameObject player, RobotHelp help )
	{
		var on = PlayerOf( player );
		// One that does both does less of either
		float part = help == RobotHelp.Both ? 0.5f : 1;
		if ( help is RobotHelp.Health or RobotHelp.Both && Get( on, "Health" ) is > 0 and { } health && Get( on, "MaxHealth" ) is { } most )
			Set( on, "Health", MathF.Min( health + most * part, MathF.Max( most, health ) ) );
		if ( help is RobotHelp.Suit or RobotHelp.Both && Get( on, "Armour" ) is { } armor && Get( on, "MaxArmour" ) is { } full )
			Set( on, "Armour", MathF.Min( armor + full * part, MathF.Max( full, armor ) ) );
	}
}
