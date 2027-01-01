using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;
using Sandbox.Npcs.Schedules;

namespace Prey;

/// <summary>
/// What only one kind of Typhon does. A Weaver sends out a whole swarm of cystoids, drops some as it's hurt, flees and calls for
/// help. A Nightmare strikes fear into people, backs off once it has had enough, and ducks under what's low. A Technopath has
/// turrets float about it. A nest waits, flares up as someone comes near, and bursts. The host decides all of it.
/// </summary>
public sealed partial class Typhon
{
	// ---- A Weaver's swarm

	/// <summary>How many cystoids of one's own may be about.</summary>
	int MostCystoids => Kind.Gait == Gait.Still ? 4 : 12;

	int volley;
	TimeUntil dropAgain, alarmAgain, fleeAgain, fleeEnds;
	GameObject fledFrom;

	/// <summary>Lets one go, thrown out to where it faces.</summary>
	void Release( Move move )
	{
		// A swarm isn't always of the same size
		if ( hitsDone <= 1 )
			volley = Game.Random.Int( 8, 12 );
		if ( move.Hits.Length > 1 && hitsDone > volley )
			return;
		if ( Kind.Gait == Gait.Still )
		{
			MakeCystoid( WorldPosition + Vector3.Up * Kind.Height * 1.2f * Space.Metre, 0 );
			return;
		}
		var way = Rotation.LookAt( Target.IsValid() ? (MiddleOf( Target ) - Middle).Normal : Pilot is not null ? (Aim - Middle).Normal : WorldRotation.Forward )
			* Rotation.From( Game.Random.Float( -25, 12 ), Game.Random.Float( -25, 25 ), 0 );
		float far = Target.IsValid() ? Math.Clamp( DistanceTo( Target ) / 20, 0.4f, 1 ) : 0.7f;
		MakeCystoid( BonePosition( move.Bone ) + way.Forward * 1.5f * Space.Metre + Vector3.Up * 0.3f * Space.Metre, way.Forward * MathX.Lerp( 5, 13, far ) * Space.Metre );
	}

	bool MakeCystoid( Vector3 at, Vector3 thrown )
	{
		var cystoid = TyphonKind.Get( "cystoid" );
		if ( Made().Count( x => x.Kind == cystoid ) >= MostCystoids )
			return false;
		// Not through a wall
		var free = Scene.Trace.Sphere( 7, Middle, at ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player", "npc" ).IgnoreDynamic().Run();
		var made = TyphonPrefab.Create( cystoid, false, new Transform( free.Hit ? free.EndPosition : at, WorldRotation ) );
		var npc = made.GetComponent<Typhon>();
		Belongs( npc, Target.IsValid() ? Target : grudge );
		made.NetworkSpawn();
		if ( thrown.Length > 1 && made.GetComponent<FlyingLayer>() is { } flying )
			flying.Velocity = thrown;
		return true;
	}

	/// <summary>What it does about having been hurt, other than to reel. True if that's all it does.</summary>
	bool Reacts( float damage, GameObject by )
	{
		if ( Playable || !by.IsValid() )
			return false;
		if ( Kind.Shield )
		{
			if ( dropAgain )
			{
				dropAgain = Game.Random.Float( 1.2f, 2 );
				for ( int i = Game.Random.Int( 1, 2 ); i > 0; i-- )
					MakeCystoid( Middle + Vector3.Random.WithZ( 0 ).Normal * 0.9f * Space.Metre, (Vector3.Random.WithZ( 0 ).Normal + Vector3.Up * 0.3f) * 3 * Space.Metre );
			}
			Alarm( by );
			if ( fleeAgain && current?.Kind is not MoveKind.Raise && by.WorldPosition.Distance( WorldPosition ) < 20 * Space.Metre )
				Flee( by, 4, 7 );
			return false;
		}
		if ( Kind.Mass > 1000 && Kind.Gait == Gait.Ground )
		{
			weary = sinceWeary > 4 ? damage : weary + damage;
			sinceWeary = 0;
			if ( weary > 120 && fleeAgain && Action is null )
			{
				weary = 0;
				Flee( by, 8, 25 );
				return true;
			}
		}
		return false;
	}

	float weary;
	TimeSince sinceWeary;

	/// <summary>Calls out, and those around who had nothing to do come.</summary>
	void Alarm( GameObject from )
	{
		if ( !alarmAgain )
			return;
		alarmAgain = 9;
		Shout( "Play_Weaver_Alarm_Call" );
		foreach ( var other in Scene.GetAllComponents<Typhon>().Where( x => x != this && !x.Playable && !x.dying && x.Ready && x.Kind.Gait != Gait.Still && x.WorldPosition.Distance( WorldPosition ) < 35 * Space.Metre ).ToArray() )
		{
			if ( other.FindTarget() is not null || other.Disguise is not null )
				continue;
			other.Send( from );
			if ( other.Action is null )
				other.EndCurrentSchedule();
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal void Shout( string sound ) => GetComponent<TyphonSounds>()?.Say( sound );

	/// <summary>Gets away from someone for some seconds.</summary>
	void Flee( GameObject from, float lasts, float again )
	{
		fledFrom = from;
		fleeEnds = lasts;
		fleeAgain = lasts + again;
		if ( Action is not null )
			Do( null );
		EndCurrentSchedule();
	}

	BaseSchedule Escape()
	{
		if ( fleeEnds || !fledFrom.IsValid() || Airborne )
			return null;
		var run = GetSchedule<TyphonFleeSchedule>();
		run.From = fledFrom;
		return run;
	}

	// ---- A Nightmare

	/// <summary>It's bent low, under a ceiling or a doorway.</summary>
	[Sync( SyncFlags.FromHost ), Change( nameof( OnCrouched ) )] public bool Crouched { get; private set; }

	/// <summary>How high it is while it's bent low, in metres.</summary>
	const float LowHeight = 4;

	TimeUntil lookUp;
	Vector3 duckedAt;
	TimeSince sinceLow = 10;

	bool CanCrouch => Kind.Rig.Stances.Length > 0;

	/// <summary>Looks at how much room there is above it and where it's going.</summary>
	void Duck()
	{
		if ( !CanCrouch || !lookUp )
			return;
		lookUp = 0.15f;
		bool Low( Vector3 at )
		{
			at += Vector3.Up * 1.6f * Space.Metre;
			var up = Scene.Trace.Ray( at, at + Vector3.Up * (Kind.Height - 1.7f) * Space.Metre ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player", "npc", "ragdoll", "debris" ).IgnoreDynamic().Run();
			return up.Hit && !up.StartedSolid;
		}
		var goes = Playable ? (WorldRotation * heading).WithZ( 0 ) : ((WorldPosition - duckedAt) / 0.15f).WithZ( 0 );
		duckedAt = WorldPosition;
		var ahead = goes.Length > 20 ? goes.Normal : WorldRotation.Forward;
		if ( Low( WorldPosition ) || Low( WorldPosition + ahead * 1.6f * Space.Metre ) || goes.Length > 20 && Low( WorldPosition + ahead * 3.2f * Space.Metre ) )
			sinceLow = 0;
		bool low = sinceLow < 0.8f;
		if ( low != Crouched && (current is null || low) )
			Crouched = low;
	}

	void OnCrouched( bool before, bool after )
	{
		if ( GetComponent<CapsuleCollider>() is { } body )
			body.End = Vector3.Up * ((after ? LowHeight : Kind.Height) * Space.Metre - body.Radius);
		if ( GetComponent<CharacterController>() is { } feet )
			feet.Height = (after ? LowHeight : Kind.Height) * Space.Metre;
	}

	/// <summary>Whether a move is for how it stands now. One that can't bend low has only the one way.</summary>
	bool Stands( Move move ) => !CanCrouch || move.Name.StartsWith( "low_" ) == Crouched;

	/// <summary>Everyone around it is struck with fear: people run, and players can't see straight.</summary>
	void Dread( Move move )
	{
		foreach ( var victim in Victims( Scene, Middle, (move.Radius + Kind.Height * 0.5f) * Space.Metre, this ).ToArray() )
		{
			if ( (victim.WorldPosition - WorldPosition).WithZ( 0 ).Length > move.Radius * Space.Metre || !Minds( victim ) || !Sees( victim ) )
				continue;
			Hurt( victim, move.Damage, (victim.WorldPosition - WorldPosition).WithZ( 0 ).Normal );
			if ( victim.GetComponent<PlayerController>() is { } player )
				TyphonDread.Strike( player, 6 );
			else if ( victim.GetComponent<Person>() is { } person )
				person.Terrify( GameObject, 7 );
			else if ( victim.GetComponent<Typhon>() is { } typhon )
			{
				typhon.burnedBy = GameObject;
				typhon.Suffer( "Fear", 4 );
				typhon.Frighten( 4 );
			}
		}
	}

	// ---- A Technopath's turrets

	/// <summary>How many float about it, how far out, and how many it brings along.</summary>
	const int MostTurrets = 3, OwnTurrets = 2;

	TimeUntil nextSpark = 1;
	bool armed;

	/// <summary>Those it has in the air, in the order that they go round it.</summary>
	internal IEnumerable<RobotTurret> Turrets() => Scene.GetAllComponents<RobotTurret>().Where( x => x.Master == this && x.Health > 0 ).OrderBy( x => x.Id ).Take( MostTurrets );

	/// <summary>Where one of them belongs, or null for one that it leaves where it is.</summary>
	internal Transform? PlaceOf( RobotTurret turret )
	{
		if ( !Kind.Machines || Nulled || Dazed || Stuck || dying )
			return null;
		var all = Turrets().ToArray();
		int which = Array.IndexOf( all, turret );
		if ( which < 0 || turret.WorldPosition.Distance( WorldPosition ) > 20 * Space.Metre )
			return null;
		float around = Time.Now * 22 + which * 360f / all.Length;
		var out_ = Rotation.FromYaw( around ).Forward;
		var foe = grudge.IsValid() && !grudgeEnds ? (grudge.WorldPosition - WorldPosition).WithZ( 0 ).Normal : out_;
		return new Transform( WorldPosition + out_ * 2.3f * Space.Metre + Vector3.Up * (1.3f + 0.25f * MathF.Sin( Time.Now * 1.4f + which * 2 )) * Space.Metre, Rotation.LookAt( foe.Length > 0.5f ? foe : out_ ) );
	}

	void UpdateTurrets()
	{
		if ( !armed && Ready )
		{
			armed = true;
			for ( int i = 0; i < OwnTurrets && !Turrets().Skip( OwnTurrets - 1 ).Any(); i++ )
			{
				var at = WorldPosition + WorldRotation * new Vector3( 0, i == 0 ? 1.6f : -1.6f, 0.9f ) * Space.Metre;
				if ( RobotKind.All.FirstOrDefault( x => x.Id == "turrethostile" ) is not { } kind )
					break;
				var free = Scene.Trace.Sphere( 16, Middle, at ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player", "npc" ).IgnoreDynamic().Run();
				var made = RobotPrefab.Create( kind, new Transform( free.EndPosition, WorldRotation ) );
				made.GetComponent<RobotTurret>().TakeAtOnce( this );
				made.NetworkSpawn();
			}
		}
		if ( !nextSpark )
			return;
		nextSpark = Game.Random.Float( 1, 2.4f );
		var held = Turrets().Where( x => PlaceOf( x ) is not null ).ToArray();
		if ( held.Length > 0 )
			Tether( Middle, Game.Random.FromArray( held ).Middle );
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	void Tether( Vector3 from, Vector3 to ) => RobotEffects.Bolt( Scene, from, to );

	// ---- A nest

	/// <summary>It's about to burst.</summary>
	[Sync( SyncFlags.FromHost ), Change( nameof( OnPrimed ) )] public bool Primed { get; private set; }

	/// <summary>How near someone has to come, how fast, and how long it takes from then on. As in the game.</summary>
	const float Alerts = 6, Sneaks = 2, Swells = 0.8f;

	TimeUntil bursts;
	bool hollow;

	bool IsNest => Kind.Gait == Gait.Still && Kind.Swarm > 0;

	void UpdateNest()
	{
		if ( Primed )
		{
			if ( bursts )
				BurstOpen();
			return;
		}
		if ( Playable || Stuck || !lookUp )
			return;
		lookUp = 0.12f;
		foreach ( var victim in Victims( Scene, Middle, Alerts * Space.Metre, this ) )
		{
			// Those who are careful get past it
			if ( IsSomeone( victim ) && (VelocityOf( victim ).Length > Sneaks * Space.Metre || MiddleOf( victim ).Distance( Middle ) < 1.6f * Space.Metre) && Sees( victim ) )
			{
				Prime( victim );
				return;
			}
		}
	}

	internal void Prime( GameObject by )
	{
		if ( Primed || dying )
			return;
		if ( by.IsValid() )
			Send( by );
		bursts = Swells;
		Primed = true;
	}

	void BurstOpen()
	{
		SpillAll();
		Health = 0;
		((IDamageable)this).OnDamage( new DamageInfo( 1000, GameObject, null ) { Position = Middle } );
	}

	/// <summary>All that's in it comes out.</summary>
	void SpillAll()
	{
		if ( hollow || !IsNest )
			return;
		hollow = true;
		var out_ = Kind.Clings == Clings.Wall ? WorldRotation.Forward : Kind.Clings == Clings.Ceiling ? Vector3.Down : Vector3.Up;
		for ( int i = 0; i < Kind.Swarm; i++ )
		{
			var way = (out_ + Vector3.Random * 0.8f).Normal;
			// They're on their own from here on
			var made = TyphonPrefab.Create( TyphonKind.Get( "cystoid" ), false, new Transform( Middle + way * 0.5f * Space.Metre, Rotation.LookAt( way.WithZ( 0 ) ) ) );
			var npc = made.GetComponent<Typhon>();
			npc.Friend = Pilot?.GameObject ?? Friend;
			if ( grudge.IsValid() )
				npc.Send( grudge );
			made.NetworkSpawn();
			if ( made.GetComponent<FlyingLayer>() is { } flying )
				flying.Velocity = way * Game.Random.Float( 3, 6 ) * Space.Metre;
		}
	}

	void OnPrimed( bool before, bool after )
	{
		if ( !Ready || !after )
			return;
		GetComponent<TyphonSounds>()?.Say( "Play_CystoidNest_Alert" );
		if ( !Renderer.IsValid() || PreyGameMount.Current is not { } host || Kind.Lit is not { } lit )
			return;
		var its = Renderer.Model.Materials.ToArray();
		for ( int i = 0; i < its.Length; i++ )
		{
			var name = its[i]?.Name ?? "";
			name = name.Substring( name.LastIndexOf( '/' ) + 1 ).Split( '.' )[0];
			if ( name.LastIndexOf( '_' ) is > 0 and var cut && int.TryParse( name[(cut + 1)..], out int index ) && Kind.LooseKeys.Contains( new MaterialKey( lit, index ) ) )
				Renderer.Materials.SetOverride( i, Material.Load( host.MaterialUri( new MaterialKey( lit, index ) ) ) );
		}
		TyphonEffects.Light( Renderer.GameObject, new Color( 1, 0.45f, 0.08f ), 3, 180 );
	}

	/// <summary>Finds the wall or the ceiling that it's to hang on. Without any it stays where it is.</summary>
	void Cling()
	{
		if ( Kind.Clings == Clings.Floor )
			return;
		var from = WorldPosition + Vector3.Up * 40;
		SceneTraceResult Reach( Vector3 way, float far ) => Scene.Trace.Ray( from, from + way * far * Space.Metre ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player", "npc" ).IgnoreDynamic().Run();
		if ( Kind.Clings == Clings.Ceiling )
		{
			var up = Reach( Vector3.Up, 25 );
			if ( up.Hit )
				WorldPosition = up.HitPosition - Vector3.Up * Kind.Lift * Space.Metre;
			return;
		}
		SceneTraceResult? best = null;
		for ( int i = 0; i < 24; i++ )
		{
			var hit = Reach( Rotation.FromYaw( i * 15 ).Forward, 8 );
			if ( hit.Hit && MathF.Abs( hit.Normal.z ) < 0.3f && (best is not { } so || hit.Distance < so.Distance) )
				best = hit;
		}
		if ( best is not { } wall )
			return;
		// As high as there's wall for it
		var high = Scene.Trace.Ray( wall.HitPosition + wall.Normal * 6, wall.HitPosition + wall.Normal * 6 + Vector3.Up * 1.6f * Space.Metre ).WithoutTags( "trigger", "player", "npc" ).IgnoreDynamic().Run();
		WorldPosition = high.EndPosition + wall.Normal * -5 - Vector3.Up * (Kind.Lift * Space.Metre + (high.Hit ? 4 : 0));
		WorldRotation = Rotation.LookAt( wall.Normal.WithZ( 0 ).Normal );
	}
}

/// <summary>Gets away from someone, as far as it can.</summary>
public sealed class TyphonFleeSchedule : BaseSchedule
{
	public GameObject From { get; set; }
	public override int Priority => 34;
	public override bool Interruptible => false;

	protected override void OnStart()
	{
		var npc = (Typhon)Npc;
		if ( !From.IsValid() )
			return;
		var away = (npc.WorldPosition - From.WorldPosition).WithZ( 0 ).Normal;
		Vector3? best = null;
		float most = float.MinValue;
		for ( int i = 0; i < 10; i++ )
		{
			var to = npc.WorldPosition + Rotation.FromYaw( Game.Random.Float( -80, 80 ) ) * away * Game.Random.Float( 6, 16 ) * Space.Metre;
			if ( npc.Kind.Gait == Gait.Hover )
			{
				var free = npc.Scene.Trace.Sphere( 24, npc.Middle, to.WithZ( npc.Middle.z ) ).IgnoreGameObjectHierarchy( npc.GameObject ).WithoutTags( "trigger", "player", "npc" ).IgnoreDynamic().Run();
				to = free.EndPosition;
			}
			else if ( npc.Movement?.ProjectPoint( to ) is { } there )
				to = there;
			else
				continue;
			float good = to.Distance( From.WorldPosition ) + Game.Random.Float( 60 );
			if ( good > most )
				(most, best) = (good, to);
		}
		if ( best is { } spot )
			AddTask( new TyphonGoTask( () => spot, 1, true ) { Longest = 4, Gives = true } );
		else
			AddTask( new Sandbox.Npcs.Tasks.WaitTask( 0.4f ) );
	}
}

/// <summary>Fear, as the player who has it sees it: it's dark at the edges, colours come apart, and nothing holds still.</summary>
[Hide]
public sealed class TyphonDread : Component
{
	TimeSince age;
	float lasts, trembles;
	Vignette dark;
	ChromaticAberration apart;

	/// <summary>Host only.</summary>
	internal static void Strike( PlayerController player, float lasts ) => Show( player.GameObject, lasts );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Show( GameObject player, float lasts )
	{
		if ( player.IsValid() && !player.IsProxy )
			Feel( player.Scene, lasts );
	}

	/// <summary>Has whoever plays on this machine feel it, and nobody else.</summary>
	/// <param name="trembles">How much everything shakes at first, in degrees.</param>
	internal static void Feel( Scene scene, float lasts, float trembles = 0 )
	{
		if ( Application.IsDedicatedServer || scene.Camera is not { } camera )
			return;
		var on = camera.GetComponent<TyphonDread>() ?? camera.AddComponent<TyphonDread>();
		(on.age, on.lasts, on.trembles) = (0, lasts, trembles);
	}

	protected override void OnStart()
	{
		dark = AddComponent<Vignette>();
		dark.Color = Color.Black;
		dark.Intensity = 0;
		apart = AddComponent<ChromaticAberration>();
		apart.Scale = 0;
	}

	protected override void OnUpdate()
	{
		float strength = MathF.Min( age / 0.15f, 1 ) * Math.Clamp( (lasts - age) / 2, 0, 1 );
		if ( age > lasts )
		{
			Destroy();
			return;
		}
		float beats = 0.8f + 0.2f * MathF.Sin( Time.Now * 9 );
		if ( dark.IsValid() )
			(dark.Intensity, dark.Smoothness) = (strength * beats, 1);
		if ( apart.IsValid() )
			apart.Scale = strength * 0.9f * beats;
	}

	protected override void OnPreRender()
	{
		float strength = MathF.Min( age / 0.15f, 1 ) * Math.Clamp( (lasts - age) / 2, 0, 1 );
		WorldRotation *= Rotation.From( MathF.Sin( Time.Now * 5.3f ) * 1.1f * strength, MathF.Sin( Time.Now * 3.7f ) * 1.4f * strength, MathF.Sin( Time.Now * 2.9f ) * 3.5f * strength );
		if ( trembles <= 0 )
			return;
		float shakes = trembles * strength * MathF.Exp( -age * 0.55f );
		WorldRotation *= Rotation.From( MathF.Sin( Time.Now * 47 ) * shakes, MathF.Sin( Time.Now * 39 + 1 ) * shakes, MathF.Sin( Time.Now * 31 + 2 ) * shakes * 0.6f );
	}

	protected override void OnDestroy()
	{
		dark?.Destroy();
		apart?.Destroy();
	}
}

/// <summary>What a Technopath's blast leaves: electricity that jumps at whoever is near, for a few seconds. Seen on every machine.</summary>
public sealed class TyphonHazard : Component
{
	/// <summary>How long it stays, how far it jumps, to how many at once and how hard. As in the game.</summary>
	const float Lasts = 4, Reach = 5, Harm = 6;
	const int Jumps = 4;

	Typhon maker;
	TimeSince age;
	TimeUntil next;

	internal static void Leave( Typhon maker, Vector3 at )
	{
		// Not one on top of another
		if ( maker.Scene.GetAllComponents<TyphonHazard>().Count( x => x.maker == maker ) >= 2 )
			return;
		var go = maker.Scene.CreateObject( true );
		go.Name = "Electrical hazard";
		go.Flags |= GameObjectFlags.NotSaved;
		go.WorldPosition = at;
		go.AddComponent<TyphonHazard>().maker = maker;
		go.NetworkSpawn();
	}

	protected override void OnStart()
	{
		age = 0;
		next = 0.5f;
		if ( Application.IsDedicatedServer )
			return;
		if ( EffectPlayer.At( Scene, new Transform( Vector3.Zero, Rotation.Identity ), GameObject, Lasts - 0.4f, 0.7f, TyphonDress.Core ) is null )
			TyphonEffects.BuildAura( GameObject, Aura.Electric, Space.Metre );
		TyphonEffects.Light( GameObject, new Color( 0.45f, 0.65f, 1 ), 2.5f, 260 );
		TyphonSpot.Put( GameObject, "Play_Env_EMP_Sparks" );
	}

	protected override void OnUpdate()
	{
		if ( IsProxy )
			return;
		if ( age > Lasts )
		{
			DestroyGameObject();
			return;
		}
		if ( !next || !maker.IsValid() )
			return;
		next = 1.25f * Game.Random.Float( 0.5f, 1.3f );
		int left = Jumps;
		foreach ( var victim in Typhon.Victims( Scene, WorldPosition, Reach * Space.Metre, maker ).OrderBy( x => x.WorldPosition.Distance( WorldPosition ) ).ToArray() )
		{
			var at = Typhon.MiddleOf( victim );
			if ( Scene.Trace.Ray( WorldPosition + Vector3.Up * 6, at ).IgnoreGameObjectHierarchy( victim ).WithoutTags( "trigger", "player", "npc" ).IgnoreDynamic().Run().Hit )
				continue;
			Jump( at );
			maker.Hurt( victim, Harm, (at - WorldPosition).Normal );
			Typhon.StunRobot( victim );
			if ( --left == 0 )
				break;
		}
		// It goes for something, even with nobody there
		if ( left == Jumps )
		{
			var way = (Vector3.Random + Vector3.Down * 0.2f).Normal;
			Jump( Scene.Trace.Ray( WorldPosition + Vector3.Up * 6, WorldPosition + way * 2.5f * Space.Metre ).WithoutTags( "trigger" ).Run().EndPosition );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	void Jump( Vector3 to ) => RobotEffects.Bolt( Scene, WorldPosition + Vector3.Up * 4, to );
}
