using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;

namespace Prey;

/// <summary>
/// Someone of the station's crew. Those with a gun fight whatever is after them, with this game's weapons or any other's,
/// and the others run and hide. They talk, follow whoever asks them to, and may lose their mind to a Telepath. The host
/// decides everything; the others show it.
/// </summary>
public sealed partial class Person : BaseCombatNpc, Component.IPressable
{
	/// <summary>Which of the spawn menu's entries made them.</summary>
	[Property, Sync( SyncFlags.FromHost )] public string RoleId { get; set; }

	/// <summary>Who of the crew they are. One that suits is picked when it's left open.</summary>
	[Property, Sync( SyncFlags.FromHost ), Change( nameof( OnWho ) )] public string PersonId { get; set; }

	/// <summary>Someone else is in their head, and has them walk up to people to burst.</summary>
	[Sync( SyncFlags.FromHost )] public bool Controlled { get; private set; }

	/// <summary>What they're doing, or null when they're free to get about.</summary>
	[Sync( SyncFlags.FromHost )] public string Action { get; private set; }

	/// <summary>Goes up with every new action, so that the same one twice counts as two.</summary>
	[Sync( SyncFlags.FromHost ), Change( nameof( OnActionChanged ) )] public int ActionCount { get; private set; }

	/// <summary>How they hold themselves, by the numbers in <see cref="PersonRigs"/>.</summary>
	[Sync( SyncFlags.FromHost )] public int Stance { get; private set; }

	/// <summary>Whom they look at, and whom they point their gun at.</summary>
	[Sync( SyncFlags.FromHost )] public GameObject Watching { get; private set; }
	[Sync( SyncFlags.FromHost )] public GameObject AimingAt { get; private set; }

	/// <summary>They're stuck in foam.</summary>
	[Sync( SyncFlags.FromHost )] public bool Stuck { get; internal set; }

	/// <summary>How much foam weighs them down, from 0 to 1.</summary>
	internal float Burden { get; set; }

	internal PersonKind Who => who?.Id == PersonId ? who : who = PreyGameMount.Current?.People.FirstOrDefault( x => x.Id == PersonId );
	internal PersonRole Role => PersonRole.Get( RoleId );
	internal TyphonAssets Assets { get; private set; }
	internal bool Ready => Assets is not null && animator is not null;
	internal TyphonAnimator Shown => animator;
	internal float Speed { get; private set; }
	internal Vector3 Middle => WorldPosition + Vector3.Up * (Who?.Height ?? 1.8f) * Space.Metre * 0.5f;

	/// <summary>Whether it's the Telepath's own doing. It has them do as it likes.</summary>
	internal TyphonThrall Thrall => GetComponent<TyphonThrall>();
	internal bool IsTaken => Controlled || Thrall.IsValid();
	internal bool IsArmed => Weapon.IsValid() && Weapon.Holder == this;

	PersonKind who;
	TyphonAnimator animator;
	PersonLines lines;
	Move current;
	Vector3 previousPosition, velocity;

	/// <summary>Which face they make, by the game's animations of those.</summary>
	internal string Feels => $"Emotions/{(IsTaken ? "Pain" : Action?.StartsWith( "flinch" ) == true || Action == "stunned" || Stuck ? "Pain" : Stance switch
	{
		PersonRigs.Scared => "Shocked", PersonRigs.Cowering => "Scared", PersonRigs.Aiming => "Angry", PersonRigs.Ready => "Worried", _ => likes,
	})}";

	string likes = "Worried";

	// ---- Coming to be

	protected override void OnStart()
	{
		if ( Networking.IsHost && string.IsNullOrEmpty( PersonId ) && PreyGameMount.Current is { } host && Role is { } role )
		{
			// Someone who isn't around yet, as long as there's anyone left
			var here = Scene.GetAllComponents<Person>().Select( x => x.PersonId ).ToHashSet();
			var able = role.Of( host.People );
			var fresh = able.Where( x => !here.Contains( x.Id ) ).ToArray();
			PersonId = Game.Random.FromArray( fresh.Length > 0 ? fresh : able )?.Id;
			if ( Who is { } chosen )
				Health = MaxHealth = chosen.Health;
		}
		// One who's been saved has been freed if they aren't on that side any more
		if ( Networking.IsHost )
			Controlled = Role?.Controlled == true && Faction == Factions.Monster;
		base.OnStart();
		begun = true;
		previousPosition = WorldPosition;
		likes = Game.Random.FromArray( new[] { "Worried", "Curious", "Skeptical", "Sad", "Puzzled" } );
		_ = Load();
	}

	bool begun, loading;

	/// <summary>Others hear who it is a moment after the person comes to be.</summary>
	void OnWho( string before, string after )
	{
		if ( begun && !Ready )
			_ = Load();
	}

	async Task Load()
	{
		if ( loading || PreyGameMount.Current is not { } host || Who is null )
			return;
		loading = true;
		DisplayName = Who.Title;
		GameObject.Name = Who.Title;

		TyphonAssets assets;
		try
		{
			assets = await host.GetAssets( Who );
		}
		catch ( Exception e )
		{
			Log.Warning( $"Couldn't load {Who.Title}: {e.Message}" );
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
		PersonSounds.Add( this );
		PersonFace.Add( this );
		PrepareHurts();
		if ( Action is not null )
			OnActionChanged( 0, ActionCount );
		if ( Networking.IsHost )
		{
			// Those that come together don't all begin to talk at once
			said[Bark.Wander] = Time.Now + Game.Random.Float( 5, 18 );
			said[Bark.Approach] = Time.Now + Game.Random.Float( 1, 4 );
			nextFidget = Game.Random.Float( 3, 12 );
			lines = await host.GetPersonLines();
		}
	}

	/// <summary>The engine makes an NPC's ragdoll along with it, which is before this one has its model.</summary>
	void DressRagdoll()
	{
		foreach ( var ragdoll in Renderer.GetComponents<ModelPhysics>( true ) )
			ragdoll.Model = Renderer.Model;
	}

	// ---- What they do

	/// <summary>Begins a move, or ends the one they're in. Host only.</summary>
	internal bool Do( Move move )
	{
		if ( move is not null && !Ready )
			return false;
		Action = move?.Name;
		ActionCount++;
		if ( move is not null )
			EndCurrentSchedule();
		return true;
	}

	internal bool Do( string act ) => Who?.Find( act ) is { } move && Do( move );

	void OnActionChanged( int before, int after )
	{
		current = Who?.Find( Action );
		animator?.Play( current );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !IsValid || !Ready || Health <= 0 )
			return;

		HoldUnseen();
		ShowMind();
		if ( Networking.IsHost )
		{
			UpdateBurning();
			if ( !IsValid || Health <= 0 )
				return;
		}
		float delta = Time.Delta;
		if ( delta > 0 )
		{
			// Where they really went, however they got there
			var went = (WorldPosition - previousPosition) / delta;
			velocity = Vector3.Lerp( velocity, went.Length < 1500 ? went : 0, Math.Clamp( delta * 8, 0, 1 ) );
			Speed = velocity.WithZ( 0 ).Length;
			previousPosition = WorldPosition;
		}
		if ( Networking.IsHost )
			Decide( Math.Min( delta, 0.1f ) );
		if ( IsValid && Health > 0 )
			Show( delta );
	}

	/// <summary>Picks their animations to the moment. On every machine.</summary>
	void Show( float delta )
	{
		animator.Stance = IsTaken && !IsArmed ? PersonRigs.Controlled : Stance;
		float way = Speed < 12 ? 0 : MathX.DeltaDegrees( WorldRotation.Yaw(), velocity.WithZ( 0 ).EulerAngles.yaw );
		// Whatever is going on, their feet stay down when they hardly move
		animator.Update( delta * (1 - 0.35f * Burden), Speed < 6 ? 0 : Speed, way );

		Turn( AimingAt.IsValid() && Stance == PersonRigs.Aiming && current is null ? AimingAt : null, ref pointed, 55, 60, delta * 6, animator.Point );
		Turn( current is null || Assets.Rig.Rig.Fidgets.Contains( current ) ? Watching : null, ref looked, 75, 35, delta * 4, animator.Look );

		if ( IsArmed )
		{
			// The gun says when it goes off, whichever game it's from
			int left = Weapon.Clip1;
			if ( left < loaded || Weapon.IsReloading && !reloading )
				animator.PlayUpper( Weapon.IsReloading && !reloading ? PersonRigs.Reload : PersonRigs.Fire );
			(loaded, reloading) = (left, Weapon.IsReloading);
		}
	}

	int loaded;
	bool reloading;
	Vector3 pointed, looked;

	/// <summary>Turns a part of them to someone: by how many degrees to the left and down, and how far they are with that.</summary>
	void Turn( GameObject to, ref Vector3 now, float yaw, float pitch, float step, Action<float, float, float> set )
	{
		var goal = now.WithZ( 0 );
		if ( to.IsValid() )
		{
			var eyes = WorldPosition + Vector3.Up * EyeHeight;
			var target = to.GetComponent<PlayerController>() is { } player ? player.EyePosition : to.GetComponent<BaseNpc>() is { } npc ? npc.WorldPosition + Vector3.Up * npc.EyeHeight : Typhon.MiddleOf( to );
			var angles = WorldTransform.WithScale( 1 ).RotationToLocal( Rotation.LookAt( target - eyes ) ).Angles().Normal;
			if ( MathF.Abs( angles.yaw ) < yaw + 35 )
				goal = new Vector3( Math.Clamp( angles.yaw, -yaw, yaw ), Math.Clamp( angles.pitch, -pitch, pitch ), 1 );
		}
		now = now.z <= 0.01f ? goal.WithZ( Math.Min( goal.z, step ) ) : Vector3.Lerp( now, goal, Math.Clamp( step, 0, 1 ) );
		set( now.x, now.y, now.z );
	}

	/// <summary>Where nothing is drawn, their gun still has to be somewhere to fire from.</summary>
	void HoldUnseen()
	{
		if ( Application.IsHeadless && IsArmed )
			Weapon.WorldTransform = new Transform( WorldPosition + Vector3.Up * EyeHeight * 0.85f + WorldRotation.Forward * 18, WorldRotation );
	}

	/// <summary>Any weapon goes where the game's own ones do, in their right hand.</summary>
	protected override void OnPreRender()
	{
		base.OnPreRender();
		if ( !Ready || !IsArmed || !Renderer.IsValid() || !Renderer.TryGetBoneTransform( "r_handProp_jnt", out var hand ) )
			return;
		Weapon.WorldTransform = hand.WithScale( 1 ).ToWorld( InHand );
		if ( Weapon.WorldModel is { } shown && shown.IsValid() && shown.Enabled != Drawn )
			shown.Enabled = Drawn;
	}

	/// <summary>Where a weapon's grip is by that bone: ahead of it is forward, and its top is up.</summary>
	internal static Transform InHand { get; set; } = PersonHand.Grip;

	/// <summary>They only have it out when there's a reason to.</summary>
	bool Drawn => Stance is PersonRigs.Ready or PersonRigs.Aiming || IsTaken;

	// ---- Deciding

	TimeUntil nextAlarm, nextFidget, flinchAgain, burst, nextLook, frees;
	bool bursting, wasTaken;
	GameObject threat;

	void Decide( float delta )
	{
		if ( Stuck && frees )
		{
			Stuck = false;
			Do( "breakfree" );
		}
		if ( Action is not null && !Stuck && animator.Finished && animator.Move == current )
		{
			var ended = Action;
			Do( (Move)null );
			if ( ended == "stunned" && wokeFree )
				wokeFree = false;
		}

		var thrall = Thrall;
		if ( thrall.IsValid() != wasTaken )
		{
			wasTaken = thrall.IsValid();
			Do( wasTaken ? "taken" : "freed" );
			if ( wasTaken )
				Say( Bark.Taken, true );
			else
				Leader = null;
		}
		if ( thrall.IsValid() && thrall.Bursting && !IsArmed && Action != "burst" )
			Do( "burst" );

		// Nobody stands about with their arms crossed while something comes for them
		if ( nextAlarm && !IsTaken && !Stuck )
		{
			nextAlarm = 0.25f;
			Listen();
			if ( !IsArmed )
				threat = FindThreat();
			if ( Action is not null && Assets.Rig.Rig.Fidgets.Contains( current ) && (IsArmed ? Senses.IsValid() && Senses.VisibleHostiles.Any( x => IsLiveTarget( x ) ) || IsLiveTarget( feared ) && !forgets : threat.IsValid()) )
			{
				nextFidget = Game.Random.Float( 8, 20 );
				Do( (Move)null );
			}
		}
		if ( Leader.IsValid() )
			home = WorldPosition;
		UpdateStance();
		if ( Controlled && !thrall.IsValid() )
			Approach();
		else if ( !IsTaken && Action is null && Stance == PersonRigs.Relaxed && Speed < 5 && nextFidget && !Leader.IsValid() )
		{
			nextFidget = Game.Random.Float( 8, 20 );
			if ( Assets.Rig.Rig.Fidgets is { Length: > 0 } fidgets )
				Do( Game.Random.FromArray( fidgets ) );
		}
		if ( !IsTaken && Stance == PersonRigs.Relaxed )
			Say( Bark.Wander );
		else if ( IsTaken )
			Say( Bark.Wander );
	}

	void UpdateStance()
	{
		var schedule = ActiveSchedule;
		if ( IsArmed )
		{
			bool fights = schedule is CombatEngageSchedule;
			AimingAt = fights ? ((CombatEngageSchedule)schedule).Target : null;
			bool alert = !Panics && (fights || schedule is CombatSearchSchedule || Animation.WeaponStance == Sandbox.Npcs.Layers.AnimationLayer.WeaponStances.Ready);
			Stance = Panics ? PersonRigs.Scared : fights ? PersonRigs.Aiming : alert ? PersonRigs.Ready : PersonRigs.Relaxed;
			if ( fights && !fought )
				Say( Bark.Notice, true, AimingAt );
			else if ( fights )
				Say( Bark.Taunt, false, AimingAt );
			else if ( fought )
				Say( IsLiveTarget( foe ) ? Bark.Lost : Bark.Killed, true, foe );
			else if ( schedule is CombatSearchSchedule )
				Say( Bark.Search );
			fought = fights;
			foe = AimingAt ?? foe;
		}
		else
		{
			AimingAt = null;
			Stance = IsTaken ? PersonRigs.Relaxed : Panics ? PersonRigs.Scared : schedule is PersonCowerSchedule ? PersonRigs.Cowering : threat.IsValid() ? PersonRigs.Scared : PersonRigs.Relaxed;
		}

		if ( !nextLook )
			return;
		nextLook = 0.4f;
		Watching = AimingAt ?? threat;
		if ( Watching.IsValid() )
			return;
		// Whoever comes by, or someone who's talking
		Watching = Leader.IsValid() ? Leader : Scene.GetAllComponents<PlayerController>().Select( x => x.GameObject ).Concat( Scene.GetAllComponents<Person>().Where( x => x != this && x.talks > Time.Now ).Select( x => x.GameObject ) )
			.Where( x => x.WorldPosition.Distance( WorldPosition ) < 5 * Space.Metre ).OrderBy( x => x.WorldPosition.Distance( WorldPosition ) ).FirstOrDefault();
		if ( !IsTaken && Stance == PersonRigs.Relaxed && Watching.IsValid() && Watching.GetComponent<PlayerController>() is not null )
			Say( Bark.Approach );
	}

	bool fought;
	GameObject foe;

	/// <summary>Notices a Nightmare, which gets a word out of anyone.</summary>
	void Listen()
	{
		if ( IsTaken || said.GetValueOrDefault( Bark.Nightmare ) > Time.Now || Senses is null )
			return;
		foreach ( var seen in Senses.VisibleHostiles.Concat( Senses.VisibleThreats ) )
		{
			if ( seen.IsValid() && seen.GetComponent<Typhon>() is { Kind.Id: "nightmare" } )
			{
				if ( Say( Bark.Nightmare, true ) )
					said[Bark.Nightmare] = Time.Now + 90;
				return;
			}
		}
	}

	/// <summary>Walks up to people, against their will, and bursts by them.</summary>
	void Approach()
	{
		if ( bursting )
		{
			Movement?.Stop();
			if ( burst )
				Burst();
			return;
		}
		if ( Action is not null || Stuck )
			return;
		if ( nextSteer )
		{
			nextSteer = 0.25f;
			prey = Senses.IsValid() ? Senses.FindBestTarget() ?? Senses.FindNearestVisible( Disposition.Hostile ) ?? (IsLiveTarget( prey ) ? prey : null) : null;
			if ( prey.IsValid() && Movement is { } movement )
			{
				float far = prey.WorldPosition.Distance( WorldPosition ) / Space.Metre;
				if ( far < 2.6f )
				{
					bursting = true;
					burst = 1.1f;
					Do( "burst" );
					Say( Bark.Charge, true );
					return;
				}
				Say( noticed == prey ? Bark.Approach : Bark.Notice, noticed != prey );
				noticed = prey;
				movement.MoveTo( prey.WorldPosition, 30, far < 7 ? movement.RunSpeed : movement.WalkSpeed );
			}
		}
	}

	TimeUntil nextSteer;
	GameObject prey, noticed;

	void Burst()
	{
		const float reach = 5 * Space.Metre;
		var at = WorldPosition + Vector3.Up * EyeHeight * 0.95f;
		bursting = false;
		Suffer( HeadBurst, 3 );
		TyphonBurst.Make( Scene, at, reach * 0.4f, BurstLook.Psychic, "Play_NPC_HumanPossessed_HeadExplode", TyphonDress.Hit( ShotLook.Psychic, false, false ) );
		foreach ( var found in Scene.FindInPhysics( new Sphere( at, reach ) ).Select( Robot.WholeOf ).Where( x => x.IsValid() && x != GameObject ).Distinct().ToArray() )
		{
			if ( found.GetComponent<BaseNpc>() is { } other && GetDisposition( other.GameObject ) != Disposition.Hostile )
				continue;
			float part = Math.Clamp( Typhon.MiddleOf( found ).Distance( at ) / reach, 0, 1 );
			var info = new DamageInfo( 35 * (1 - part * 0.7f), GameObject, null ) { Position = Typhon.MiddleOf( found ) };
			(found.GetComponentInParent<IDamageable>() ?? found.GetComponentInChildren<IDamageable>())?.OnDamage( info );
		}
		((IDamageable)this).OnDamage( new DamageInfo( 10000, GameObject, null ) { Position = at } );
	}

	protected override BaseSchedule SelectSchedule()
	{
		if ( !Ready )
			return GetSchedule<PersonRestSchedule>();
		if ( Action is not null || Stuck )
			return GetSchedule<PersonMoveSchedule>();
		if ( IsTaken && !IsArmed )
			return GetSchedule<PersonRestSchedule>();
		if ( RunWild() is { } wild )
			return wild;
		if ( IsArmed )
		{
			threat = null;
			var next = base.SelectSchedule();
			// Wherever they were told to wait is their post
			if ( next is CombatIdleSchedule idle && home != default )
				idle.Post = home;
			return next;
		}

		threat = FindThreat();
		if ( threat.IsValid() )
		{
			float far = threat.WorldPosition.Distance( WorldPosition ) / Space.Metre;
			Say( Bark.Flee, false, threat );
			// They run while it's after them, and hide once they've got away or can't any more
			if ( far > 14 || cowered > 12 && Game.Random.Float() < 0.45f )
			{
				cowered = 0;
				var hide = GetSchedule<PersonCowerSchedule>();
				hide.From = threat;
				return hide;
			}
			var flee = GetSchedule<PersonFleeSchedule>();
			flee.From = threat;
			return flee;
		}
		if ( Leader.IsValid() )
		{
			var follow = GetSchedule<FollowSchedule>();
			follow.Target = Leader;
			return follow;
		}
		if ( strolls )
		{
			strolls = Game.Random.Float( 12, 40 );
			if ( home == default )
				home = WorldPosition;
			var stroll = GetSchedule<PersonStrollSchedule>();
			stroll.Around = home;
			return stroll;
		}
		return GetSchedule<PersonRestSchedule>();
	}

	TimeSince cowered = 100;
	TimeUntil strolls = Game.Random.Float( 6, 30 ), forgets;
	Vector3 home;
	GameObject feared;

	/// <summary>Whom to run from: someone they see, or saw a moment ago.</summary>
	GameObject FindThreat()
	{
		if ( Senses.IsValid() )
		{
			var seen = Senses.VisibleThreats.Concat( Senses.VisibleHostiles ).Where( x => IsLiveTarget( x ) && GetDisposition( x ) is (Disposition.Hostile or Disposition.Fearful) ).OrderBy( x => x.WorldPosition.Distance( WorldPosition ) ).FirstOrDefault();
			if ( seen.IsValid() && seen.WorldPosition.Distance( WorldPosition ) < 25 * Space.Metre )
			{
				feared = seen;
				forgets = 5;
			}
		}
		return !forgets && IsLiveTarget( feared ) ? feared : null;
	}

	// ---- Being hurt

	bool wokeFree;

	int slights;
	TimeSince slighted = 100;

	/// <summary>Whether they'd let it pass that a friend hit them. Not when it goes on.</summary>
	bool Forgives( GameObject from )
	{
		if ( IsTaken || !from.IsValid() || from == GameObject || GetDisposition( from ) is Disposition.Hostile or Disposition.Fearful || from.GetComponent<Typhon>() is not null )
			return false;
		// All of a shotgun's pellets are one shot
		if ( slighted > 10 )
			slights = 0;
		if ( slighted > 0.15f )
			slights++;
		slighted = 0;
		return slights < 3;
	}

	protected override void SetupRelationships()
	{
		base.SetupRelationships();
		if ( Faction == Factions.Enemy )
			SetRelationship( Factions.Monster, Disposition.Hostile );
	}

	protected override void OnDamaged( IDamageable.DamageEvent e )
	{
		bool forgiven = Forgives( e.Instigator );
		base.OnDamaged( e );
		if ( forgiven )
			ClearRelationship( e.Instigator );
		else if ( e.Instigator.IsValid() && e.Instigator == Leader )
			Leader = null;
		var tags = e.DamageInfo?.Tags;
		if ( Ready && Health <= 0 && tags?.Has( "laser" ) == true )
			Suffer( LaserDeath, 3 );
		if ( !Ready || Health <= 0 )
			return;
		if ( tags?.Has( "shock" ) == true )
		{
			Shock();
			return;
		}
		if ( e.Instigator.IsValid() && e.Instigator != GameObject && !(forgiven && (IsArmed || e.Instigator == Leader)) )
		{
			feared = e.Instigator;
			forgets = 10;
			nextAlarm = 0;
			if ( !IsArmed && !IsTaken )
				threat = feared;
			nextFidget = MathF.Max( nextFidget, 8 );
		}
		if ( e.AcceptedDamage <= 0 )
			return;
		if ( cries )
		{
			cries = Game.Random.Float( 0.8f, 1.8f );
			Cry( tags?.Has( "burn" ) == true ? Bark.Burned : Bark.Hurt );
		}
		if ( tags?.Has( "burn" ) == true && tags?.Has( "laser" ) != true && tags?.Has( Typhon.Embers ) != true )
			Kindle( e.Instigator );
		if ( !flinchAgain || Panics || Stuck || bursting || Action is "stunned" or "burst" or "taken" )
			return;
		flinchAgain = Game.Random.Float( 1.2f, 2.5f );
		var from = e.Instigator.IsValid() ? WorldTransform.WithScale( 1 ).PointToLocal( e.Instigator.WorldPosition ).WithZ( 0 ).Normal : Vector3.Forward;
		int side = MathF.Abs( from.x ) >= MathF.Abs( from.y ) ? from.x > 0 ? 0 : 1 : from.y > 0 ? 2 : 3;
		if ( IsArmed && Drawn )
			Do( $"flinch_armed_{new[] { "front", "back", "left", "right" }[side]}" );
		else if ( e.AcceptedDamage > MaxHealth * 0.3f )
			Do( Assets.Rig.Rig.Staggers[side == 1 ? 1 : 0] );
		else
			Do( Assets.Rig.Rig.Flinches[side] );
	}

	TimeUntil cries;

	/// <summary>Electricity puts them down for a while, and whoever else is in their head out of it.</summary>
	void Shock()
	{
		if ( Action == "stunned" )
			return;
		FreeMind();
		Cry( Bark.Shocked );
		Suffer( Stunning, 3 );
		Do( "stunned" );
	}

	/// <summary>Has whoever else is in their head let go, which they need a moment to get over. Host only.</summary>
	internal void Wake()
	{
		if ( !IsTaken || !Ready || Health <= 0 )
			return;
		FreeMind();
		if ( !Stuck )
			Do( "freed" );
	}

	/// <summary>Whoever else is in their head is out of it. Host only.</summary>
	internal void FreeMind()
	{
		bursting = false;
		if ( Thrall is { } thrall && thrall.IsValid() )
			thrall.Free();
		if ( Controlled )
		{
			Controlled = false;
			wokeFree = true;
			Faction = Factions.Citizen;
			foreach ( var other in Scene.GetAllComponents<BaseNpc>() )
			{
				other.ClearRelationship( GameObject );
				ClearRelationship( other.GameObject );
			}
			foreach ( var player in Scene.GetAllComponents<PlayerController>() )
				ClearRelationship( player.GameObject );
			feared = threat = foe = null;
		}
		wasTaken = false;
	}

	/// <summary>Foam has them. Host only.</summary>
	internal void Stick( float lasts )
	{
		if ( !Ready || Health <= 0 )
			return;
		frees = lasts;
		if ( Stuck )
			return;
		Stuck = true;
		bursting = false;
		Movement?.Stop();
		Do( Game.Random.FromArray( new[] { "stuck_a", "stuck_b", "stuck_c" } ) );
		Cry( Bark.Stuck );
	}

	/// <summary>Lets out what they can't help, whoever else is talking. Host only.</summary>
	void Cry( Bark bark )
	{
		if ( lines is null || Who is null || lines.For( Who, IsTaken, bark ) is not { Length: > 0 } able )
			return;
		var words = Game.Random.FromArray( Game.Random.FromArray( able ).Sounds );
		talks = Time.Now + lines.LengthOf( words );
		quietUntil = MathF.Max( quietUntil, talks + 0.5f );
		Speak( words );
	}

	protected override void OnDeath( IDamageable.DeathEvent e )
	{
		if ( Who is not null && lines?.For( Who, IsTaken, Bark.Death ) is { Length: > 0 } able && !Stuck )
			LastWords( Game.Random.FromArray( Game.Random.FromArray( able ).Sounds ) );
		base.OnDeath( e );
	}

	protected override GameObject CreateRagdoll()
	{
		DressRagdoll();
		var body = base.CreateRagdoll();
		if ( body.IsValid() )
			Buckle();
		return body;
	}

	/// <summary>Their knees give way, or they'd fall over like a plank.</summary>
	void Buckle()
	{
		var way = WorldRotation * Rotation.FromYaw( Game.Random.Float( -25, 25 ) );
		foreach ( var ragdoll in Renderer.GetComponents<ModelPhysics>() )
		{
			foreach ( var part in ragdoll.Bodies )
			{
				if ( !part.Component.IsValid() )
					continue;
				float high = (part.Component.WorldPosition.z - WorldPosition.z) / EyeHeight;
				part.Component.Velocity += high < 0.15f ? Vector3.Zero : high < 0.45f ? way.Forward * 90 + Vector3.Down * 20 : Vector3.Down * 80 + way.Forward * Game.Random.Float( -30, 45 ) + way.Right * Game.Random.Float( -30, 30 );
			}
		}
	}

	// ---- Speaking

	readonly Dictionary<Bark, float> said = new();
	float quietUntil, talks;

	/// <summary>Has them say something that suits, if they have anything to say to that. Host only.</summary>
	/// <param name="must">Whatever else they're just saying can wait.</param>
	internal bool Say( Bark bark, bool must = false, GameObject about = null )
	{
		if ( lines is null || Who is null || said.GetValueOrDefault( bark ) > Time.Now || (must ? talks : quietUntil) > Time.Now && !(must && bark == Bark.Chat) || Conversation.Busy( this ) && bark != Bark.Chat )
			return false;
		var able = lines.For( Who, IsTaken, bark, NamesOf( about ) );
		if ( able.Length == 0 )
		{
			said[bark] = Time.Now + 2;
			return false;
		}
		var rule = Game.Random.FromArray( able );
		// Those who idle only speak up now and then
		float rest = bark switch { Bark.Wander => 25, Bark.Approach => 30, Bark.Chat => 0.5f, Bark.Taunt => 9, _ => 8 };
		if ( IsTaken && bark is Bark.Wander or Bark.Approach )
			rest = 8;
		said[bark] = Time.Now + MathF.Max( bark == Bark.Chat ? 0 : rule.Cooldown, rest ) * Game.Random.Float( 1, 1.8f );
		var words = rule.Sounds.Length > 1 ? Game.Random.FromArray( rule.Sounds.Where( x => x != last ).ToArray() ) : rule.Sounds[0];
		last = words;
		float length = lines.LengthOf( words );
		talks = Time.Now + length;
		quietUntil = Conversation.Begin( this, length );
		Speak( words );
		return true;
	}

	string last;

	/// <summary>What the game's rules call someone, from the plainest to the most exact.</summary>
	static string[] NamesOf( GameObject who )
	{
		if ( !who.IsValid() )
			return Array.Empty<string>();
		if ( who.GetComponent<Typhon>() is { Kind: { } kind } )
			return kind.Id.Contains( "mimic" ) ? new[] { "Alien", "Mimic" } : kind.Id.Contains( "phantom" ) || kind.Id == "poltergeist" ? new[] { "Alien", "Phantom" } : kind.Id == "nightmare" ? new[] { "Alien", "Nightmare" } : new[] { "Alien" };
		return who.GetComponent<Robot>() is not null ? new[] { "Robot" } : who.GetComponent<PlayerController>() is not null ? new[] { "Man", "Player" } : Array.Empty<string>();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Speak( string sound )
	{
		GetComponent<PersonSounds>()?.Speak( sound );
		GetComponent<PersonFace>()?.Speak( sound );
	}

	/// <summary>What's heard of that stays where they fell.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	void LastWords( string sound )
	{
		GetComponent<PersonSounds>()?.Hush();
		TyphonSpot.Leave( Scene, Middle, new[] { sound }, null, Conversation.Loudest );
	}

	// ---- Being talked to

	bool Listens( GameObject player ) => Ready && Health > 0 && !IsTaken && !Stuck && GetDisposition( player ) is not (Disposition.Hostile or Disposition.Fearful) && !threat.IsValid();

	static GameObject PlayerOf( IPressable.Event e ) => e.Source.IsValid() ? e.Source.GetComponentInParent<PlayerController>()?.GameObject : null;

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e )
	{
		if ( PlayerOf( e ) is not { } player || !Listens( player ) )
			return null;
		return Leader == player ? new IPressable.Tooltip( "Wait here", "person_off", DisplayName ) : new IPressable.Tooltip( "Talk, and ask along", "chat", DisplayName );
	}

	bool IPressable.CanPress( IPressable.Event e ) => PlayerOf( e ) is { } player && Listens( player );

	bool IPressable.Press( IPressable.Event e )
	{
		if ( PlayerOf( e ) is { } player )
			Pressed( player );
		return true;
	}

	[Rpc.Host]
	void Pressed( GameObject player )
	{
		if ( !player.IsValid() || player.GetComponent<PlayerController>() is not { } controller || !Listens( player ) || player.WorldPosition.Distance( WorldPosition ) > 5 * Space.Metre
			|| Rpc.Caller is not null && controller.Network.Owner is { } owner && owner != Rpc.Caller )
			return;
		Leader = Leader == player ? null : player;
		if ( !Leader.IsValid() )
			home = WorldPosition;
		if ( Action is not null && Assets.Rig.Rig.Fidgets.Any( x => x.Name == Action ) )
			Do( (Move)null );
		Watching = player;
		Say( Bark.Chat, true );
	}
}

/// <summary>How a hand holds things.</summary>
internal static class PersonHand
{
	/// <summary>From the bone that props hang on to a grip whose barrel points along its X, with its top along its Z.</summary>
	public static readonly Transform Grip = new( Vector3.Zero, Rotation.Identity );
}
