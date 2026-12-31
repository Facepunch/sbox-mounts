using Sandbox;
using System;
using System.Linq;
using Cue = ShadowsOfTheEmpire.EchoEncounter.Cue;
using Move = ShadowsOfTheEmpire.LevelData.Move;
using Rig = ShadowsOfTheEmpire.LevelData.Rig;

namespace ShadowsOfTheEmpire;

// Echo Base classes 0 and 2. See COMBAT.md for the PC behavior and
// remaining differences in collision, activation and animation.
[Title( "Echo Base Jedi enemy" )]
public sealed partial class EchoCombat : MountedNpc, Component.IDamageable
{
	[Property] public string MenuPath { get; set; }
	[Property, Sync( SyncFlags.FromHost )] public bool Campaign { get; set; }
	[Property] public bool Standalone { get; set; }
	[Property, Sync( SyncFlags.FromHost )] public int Level { get; set; }
	[Property, Sync( SyncFlags.FromHost )] public int ActorIndex { get; set; }
	[Property] public int Dfob { get; set; } = -1;
	[Property, Sync( SyncFlags.FromHost )] public int CityRig { get; set; } = -1;
	bool CityTroop => !Standalone && Level is 20 or 21 or 22 or 25 or 26 or 27;
	SewerScripts sewer;
	SuprosaMission freighter;
	[Property] public int DeathRelay { get; set; } = -1;
	[Property] public int DroidKind { get; set; }
	[Property] public bool SilentHurt { get; set; }
	[Property] public float BoltDamage { get; set; } = 10;
	bool Droid => DroidKind is 3 or 4;
	int burst;
	float shotClock;
	Vector3[] previousOffsets;
	[Property, Sync( SyncFlags.FromHost )] public bool Beast { get; set; }
	[Property] public float StartHealth { get; set; }
	public EchoEncounter Encounter { get; set; }
	// Keep the authored scene link for loading. Local map roots have no network identity.
	[Property] public EchoEncounter SourceEncounter { get => GameObject.Network.Active ? null : Encounter; set => Encounter = value; }
	[Property] public bool InitialPursuit { get; set; }
	[Property] public float IdleDelay { get; set; }
	[Property] public float SightSquared { get; set; }
	[Property] public float CloseSquared { get; set; }
	[Property] public float FarSquared { get; set; }
	public int Attacks { get; private set; }
	public string State => move.ToString();
	internal bool Near;
	enum Mode { Idle, Aim, Chase, Attack, Hurt, Die }
	Mode mode;
	Rig rig;
	GameObject[] joints;
	Vector3[] previous, pose;
	Component target;
	[Sync( SyncFlags.FromHost )] byte Playback { get; set; }
	[Sync( SyncFlags.FromHost )] float SampleFrame { get; set; }
	TroopBank bank;
	float retryAt;
	Move move;
	Vector3 previousRoot;
	float fallSpeed;
	bool testedDrop;

	// 4A1FAE -> 4A3500. The first qualifying drop consumes the voice roll.
	void CheckDrop()
	{
		if ( testedDrop || Beast || Droid ) return;
		var ahead = WorldPosition + Facing * (1.5f * PcMeshes.Scale);
		var ray = Scene.Trace.Ray( ahead + Vector3.Up * (2 * PcMeshes.Scale), ahead + Vector3.Down * (4 * PcMeshes.Scale) )
			.IgnoreGameObjectHierarchy( GameObject );
		var floor = (Standalone ? ray.WithoutTags( "player", "npc", "trigger" ) : ray.WithTag( "world" )).Run();
		if ( floor.Hit || floor.StartedSolid ) return;
		testedDrop = true;
		if ( Game.Random.Float() < .5f ) NpcFx.SoundAt( this, 75, WorldPosition, Game.Random.Float( .95f, 1.05f ), 32000 );
	}
	float elapsed, timer, fade, frame;
	bool alerted;
	bool awake;
	internal override bool CombatReady => Standalone || awake && Encounter.IsValid() && Encounter.CombatPlayer.IsValid();
	float frozen;
	internal bool Freeze()
	{
		if ( Beast || Droid || Health <= 0 || mode == Mode.Hurt ) return false;
		bool first = frozen <= 0;
		frozen = 10;
		return first;
	}
	Vector3 Facing => WorldRotation * Vector3.Right;
	Vector3 Eye => WorldPosition + Vector3.Up * 36;

	internal void AddHull()
	{
		var hull = GameObject.AddComponent<BoxCollider>();
		hull.Scale = Droid ? new Vector3( 24, 24, DroidKind == 3 ? 96 : 72 ) : Beast ? new Vector3( 36,36,88 ) : new Vector3( 24,24,68 );
		hull.Center = Vector3.Up * (hull.Scale.z * 0.5f + 1);
	}

	protected override void OnStart()
	{
		if ( !MountedNpc.IsGameplay( Scene ) ) return;
		if ( !Standalone && !Networking.IsHost )
		{
			BindMapProxy();
			return;
		}
		if ( Standalone )
		{
			bank = TroopBank.ResolveTroop( MenuPath, out rig );
			if ( rig != null && Networking.IsHost )
			{
				Encounter = EchoEncounter.Join( this, bank.Bolt != null ? bank : null );
				if ( !Encounter.IsValid() ) rig = null;
			}
		}
		else rig = MapRig();
		if ( CityTroop && Level < 25 && Encounter.IsValid() ) freighter = Encounter.GetComponentInParent<SuprosaMission>();
		else if ( CityTroop && Encounter.IsValid() ) sewer = Encounter.GetComponentInParent<SewerScripts>();
		if ( rig == null )
		{
			Log.Warning( "Missing SOTE troop rig" );
			if ( Standalone && Networking.IsHost ) GameObject.Destroy();
			return;
		}
		AttachRig();
	}

	// The level bank and network actor may arrive in either order.
	Rig MapRig() => MapRig( Level, CityRig, Beast, Campaign );

	static Rig MapRig( int level, int key, bool beast, bool campaign ) => level switch
	{
		25 => FootLevel.SewerRig,
		20 or 21 or 22 or 26 or 27 => FootLevel.For( level )?.PalaceRigs is {} rigs && (uint)key < rigs.Length ? rigs[key] : null,
		_ => EchoBase.Lookup( level, beast, campaign )
	};

	void BindMapProxy()
	{
		if ( GameObject.NetworkMode != NetworkMode.Object ) return;
		rig = MapRig();
		if ( rig != null ) AttachRig();
	}

	void AttachRig()
	{
		settled = false;
		previous = new Vector3[rig.Bones.Length];
		pose = new Vector3[rig.Bones.Length];
		if ( rig.Translations != null ) previousOffsets = new Vector3[rig.Bones.Length];
		timer = IdleDelay;
		if ( Standalone ) GetComponent<ModelRenderer>().Enabled = false;
		joints = rig.Attach( GameObject, Standalone || GameObject.NetworkMode == NetworkMode.Object );
		if ( Networking.IsHost ) MaxHealth = StartHealth;
		RegisterActor( 36 );
		Pose();
	}

	protected override void OnDestroy()
	{
		ResetTeam();
		base.OnDestroy();
		if ( Encounter.IsValid() ) Encounter.Actors.Remove( this );
		Encounter = null;
		sewer = null;
		freighter = null;
		previousOffsets = previous = pose = null;
		bank = null;
		joints = null;
		target = null;
		rig = null;
	}

	void Clip( Move next )
	{
		if ( next == move ) return;
		settled = false;
		Array.Copy( pose, previous, pose.Length );
		previousRoot = joints[0].LocalPosition;
		if ( previousOffsets != null )
			for ( int i = 1; i < joints.Length; i++ ) previousOffsets[i] = joints[i].LocalPosition;
		burst = 0;
		shotClock = 0;
		move = next;
		elapsed = 0;
		if ( Droid )
		{
			// 75F610 and 75F710, rows indexed by animation state.
			fade = next switch
			{
				Move.Idle => .4f, Move.Aim => DroidKind == 3 ? .4f : 0,
				Move.Attack when DroidKind == 4 => .1f, _ => .2f
			};
			frame = next == Move.Attack ? (DroidKind == 3 ? 15 : 20) : 0;
			return;
		}
		fade = next switch
		{
			Move.Idle => Beast ? 0.3f : 0.4f, Move.Aim => 0.4f,
			Move.Walk when Beast => 0.3f, _ => 0.2f
		};
		frame = next == Move.Attack ? (Beast ? 22 : 4) : next == Move.Aim ? 0.2f : 0;
	}

	void Enter( Mode next )
	{
		if ( next == Mode.Aim && Beast ) next = Mode.Chase;
		if ( next == mode && next is Mode.Hurt or Mode.Die ) return;
		if ( next == Mode.Die && DroidKind == 4 ) Encounter.PalaceBlast( this );
		else if ( next == Mode.Die && Beast ) Encounter.Play( Cue.BeastDeath, WorldPosition );
		else if ( next == Mode.Die && !Droid && !SilentHurt && !testedDrop )
			NpcFx.SoundAt( this, Game.Random.Int( 73, 74 ), WorldPosition, Game.Random.Float( .9f, 1.1f ), 32000 );
		else if ( next == Mode.Hurt && !Beast && !Droid && !SilentHurt ) NpcFx.SoundAt( this, 72, WorldPosition, Game.Random.Float( .9f, 1.1f ), 32000 );
		else if ( next == Mode.Attack && Beast ) Encounter.Play( Cue.Roar, WorldPosition );
		mode = next;
		timer = next switch
		{
			Mode.Idle => 1.5f, Mode.Aim => 1.5f + Encounter.Roll(),
			Mode.Hurt => 1, Mode.Die => 3, _ => 1 + Encounter.Roll()
		};
		if ( next != Mode.Chase ) sidestepUntil = 0;
		if ( next == Mode.Idle ) { target = null; alerted = awake = false; }
		Clip( next switch
		{
			Mode.Aim => Move.Aim, Mode.Chase => Move.Walk, Mode.Attack => Move.Attack,
			Mode.Hurt when DroidKind == 4 => move, Mode.Hurt => Move.Hurt, Mode.Die => Move.Die, _ => Move.Idle
		} );
	}

	Move ActionClip => move == Move.Aim ? (Droid ? Move.Idle : Move.Attack) : move;

	// A guest can receive the same sample on consecutive physics ticks.
	// Never skip an in-progress blend or the first sample after a rebind.
	bool settled;
	float settledFrame;
	void Pose()
	{
		float blend = fade > 0 ? Math.Min( 1, elapsed / fade ) : 1;
		if ( settled && blend == 1 && frame == settledFrame ) return;
		settled = blend == 1;
		settledFrame = frame;
		ApplyPose( rig, joints, ActionClip, frame, Beast, blend, previousRoot, previous, previousOffsets, pose );
	}

	internal static void ApplyPose( Rig rig, GameObject[] joints, Move action, float frame, bool beast,
		float blend = 1, Vector3 previousRoot = default, Vector3[] previous = null,
		Vector3[] previousOffsets = null, Vector3[] pose = null )
	{
		var clip = rig.Clips[action];
		var heights = rig.Heights[action];
		var root = Rig.Blend( heights, Math.Clamp( frame - 1, 0, heights.Length - 1 ) );
		joints[0].LocalPosition = previousRoot + (root - previousRoot) * blend;
		for ( int i = 0; i < joints.Length; i++ )
		{
			var keys = clip[i];
			var angles = keys == null ? rig.Clips[Move.Idle][i][0] : Rig.BlendAngles( keys, Math.Clamp( frame - 1, 0, keys.Length - 1 ) );
			if ( pose != null ) angles = pose[i] = previous[i] + (angles - previous[i]) * blend;
			if ( beast && i == 9 ) angles.y += 20;
			joints[i].LocalRotation = rig.Orient( i, angles );
			if ( i > 0 && rig.Translations != null )
			{
				var offsets = rig.Translations[action][i];
				var offset = Rig.Blend( offsets, Math.Clamp( frame - 1, 0, offsets.Length - 1 ) );
				joints[i].LocalPosition = previousOffsets == null ? offset : previousOffsets[i] + (offset - previousOffsets[i]) * blend;
			}
		}
	}

	void Animate( float dt )
	{
		EchoEncounter.Gravity( this, Standalone, ref fallSpeed, dt );
		elapsed += dt;
		bool fire = false;
		float rate = Droid ? move switch
		{
			Move.Idle or Move.Aim => DroidKind == 3 ? 1 : 10,
			Move.Walk => DroidKind == 3 ? 12.5f : 30,
			Move.Attack => 15, _ => 10
		} : move switch
		{
			Move.Idle => Beast ? 20 : 2, Move.Attack => Beast ? 20 : 12,
			Move.Die when Beast => 9, Move.Aim => 0.5f, _ => 15
		};
		frame += rate * dt;
		int end = rig.Clips[ActionClip][0].Length;
		if ( frame > end )
		{
			if ( move == Move.Die ) frame = end;
			else
			{
				frame -= end - 1;
				fire = move == Move.Attack;
			}
		}
		Pose();
		if ( Standalone || GameObject.NetworkMode == NetworkMode.Object ) { Playback = (byte)move; SampleFrame = frame; }
		if ( mode != Mode.Attack ) return;
		// 4A1044 and 4A10E2. A1 emits the second shot on the next update.
		// A2 separates the two sides with a silent update below frame ten.
		if ( Droid )
		{
			// Do not issue per-PC-update burst shots at Sandbox physics frequency.
			shotClock += dt;
			if ( !fire && shotClock < .02f ) return;
			shotClock = fire ? 0 : shotClock % .02f;
		}
		if ( DroidKind == 4 )
		{
			int side = NpcRules.AssassinShot( ref burst, frame );
			if ( side != 0 ) Strike( side < 0 );
		}
		else if ( DroidKind == 3 && burst != 0 ) { burst = 0; Strike( true ); }
		else if ( fire ) { if ( DroidKind == 3 ) burst = 1; Strike(); }
	}

	internal void Hear()
	{
		if ( mode == Mode.Idle ) alerted = true;
	}

	float IDamageable.Health { get => HitPoints; set => HitPoints = value; }

	void IDamageable.OnDamage( in DamageInfo info )
	{
		if ( !Networking.IsHost || !Encounter.IsValid() || rig == null || Health <= 0 || !float.IsFinite( info.Damage ) || info.Damage <= 0 ) return;
		if ( CityTroop )
		{
			// 4A3B7B..4A3BC7 checks the hit point against the actor at +3,
			// including area hits. Do not test the shooter's present position.
			var obstruction = Scene.Trace.Ray( Eye, info.Position )
				.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "player", "npc", "trigger" ).Run();
			if ( obstruction.StartedSolid || obstruction.Hit && obstruction.Fraction < 1 ) return;
		}
		Encounter.HitEffect( info );
		bool ignored = ImperialTargets.IgnoredSource( info.Attacker );
		bool playerHit = !ignored && !Standalone && info.Attacker.IsValid() &&
			info.Attacker.GetComponentInParent<PlayerController>().IsValid();
		if ( playerHit && Encounter.CombatPlayer.IsValid() ) awake = true;
		if ( Beast )
		{
			var attacker = info.Attacker.IsValid() ? info.Attacker.GetComponentInParent<EchoCombat>() : null;
			if ( attacker.IsValid() )
			{
				if ( !attacker.Beast ) Encounter.TrooperProvoked = 15;
			}
			else if ( !ignored ) Encounter.HumanProvoked = 15;
		}
		else if ( !ignored && !Droid ) Encounter.Noise( WorldPosition, 40000, sandboxOnly: !playerHit );
		frozen = 0;
		HitPoints = Math.Max( HitPoints - info.Damage, 0 );
		if ( Health > 0 && !Beast ) Enter( Mode.Hurt );
	}

	protected override void BeginPcDeath()
	{
		ResetTeam();
		target = null;
		GetComponent<BoxCollider>( true ).Enabled = false;
		Enter( Mode.Die );
		if ( !Standalone ) Encounter.TroopDied( DeathRelay );
	}

	// PC 4A18FF enters state 6. Retire the combatant but leave its final
	// pose with the map. Only menu bodies enter Sandbox's corpse manager.
	protected override void OnDeath( IDamageable.DeathEvent death )
	{
		if ( Standalone ) base.OnDeath( death );
		else
		{
			TransferPose( Encounter.GameObject );
			if ( Encounter.Motion.IsValid() )
				Encounter.Motion.Settle( ActorIndex, new SettledTroop( Id, WorldTransform, frame, Beast, CityRig ) );
		}
	}

	internal static GameObject RestoreBody( EchoEncounter encounter, int index, SettledTroop sample )
	{
		var model = MapRig( encounter.Level, sample.CityRig, sample.Beast, encounter.Campaign );
		if ( model == null ) return null;
		var body = new GameObject( encounter.GameObject, false, $"Settled troop {index}" );
		body.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		body.WorldTransform = sample.Placement;
		ApplyPose( model, model.Attach( body, true ), Move.Die, sample.Frame, sample.Beast );
		body.Enabled = true;
		return body;
	}

	void TransferPose( GameObject root )
	{
		foreach ( var joint in joints )
			if ( joint.Parent == GameObject ) joint.SetParent( root, true );
	}

	protected override GameObject CreateRagdoll()
	{
		var body = new GameObject( true, GameObject.Name + " corpse" );
		body.WorldTransform = WorldTransform;
		var corpse = body.AddComponent<TroopCorpse>();
		corpse.MenuPath = MenuPath;
		corpse.Frame = frame;
		corpse.Beast = Beast;
		TransferPose( body );
		if ( GameObject.Network.Active && !body.NetworkSpawn() )
		{
			foreach ( var joint in joints )
				if ( joint.Parent == body ) joint.SetParent( GameObject, true );
			body.Destroy();
			return null;
		}
		return body;
	}

	Vector3 AimPoint( Component candidate ) => (Beast && candidate is EchoCombat ||
		(Beast || CityTroop) && candidate.GetComponent<PlayerController>().IsValid())
		? candidate.WorldPosition + Vector3.Up * 36 :
		ImperialTargets.Center( candidate );

	bool Clear( Component candidate ) => EchoPursuit.Clear( this, Eye, candidate, AimPoint( candidate ) );

	static bool Alive( Component actor ) => actor.IsValid() &&
		actor.GameObject.GetComponentInParent<IDamageable>() is { Health: > 0 };

	void SelectTarget( Component blocked = null )
	{
		bool scanning = mode == Mode.Idle && !alerted;
		if ( !Standalone )
		{
			// 4A0906 resolves Humn before the idle cone and noise checks,
			// including for Wampas. Only then expand the opponent list.
			var player = Encounter.CombatPlayer;
			if ( !player.IsValid() ) { target = null; awake = false; return; }
			if ( !awake )
			{
				if ( ImperialTargets.IgnorePlayers ) { target = null; alerted = false; return; }
				var delta = player.WorldPosition - WorldPosition;
				if ( !alerted && (delta.LengthSquared > SightSquared * 288 ||
					Facing.Dot( delta.Normal ) < -.2f || !Clear( player )) )
				{
					target = null;
					return;
				}
				awake = true;
			}
		}
		if ( !Beast )
		{
			target = EchoPursuit.Select( this, Eye, Facing, SightSquared, scanning, blocked, !FootSoldier );
			return;
		}
		target = null;
		float best = float.PositiveInfinity;
		foreach ( var receiver in Scene.GetAllComponents<IDamageable>() )
		{
			if ( receiver is not Component other || other.GameObject == GameObject ||
				!ImperialTargets.Hostile( other, this ) ) continue;
			var diff = other.WorldPosition - WorldPosition;
			float score = diff.LengthSquared * NpcRules.Threat( other.GetComponent<PlayerController>().IsValid(),
				other is EchoCombat { Beast: true }, Encounter.HumanProvoked > 0, Encounter.TrooperProvoked > 0 );
			if ( score >= best ) continue;
			if ( scanning && (diff.LengthSquared > SightSquared * 288 || Facing.Dot( diff.Normal ) < -.2f || !Clear( other )) ) continue;
			best = score;
			target = other;
		}
	}

	internal Vector3 Muzzle => joints[6].WorldTransform.PointToWorld( rig.Muzzle );

	void Strike( bool second = false )
	{
		if ( !Alive( target ) || ImperialTargets.Ignored( target ) ) return;
		var side = WorldRotation * Vector3.Forward;
		// The original PC emitter is actor-relative. Follow the animated
		// full-detail muzzle cap of this rig.
		Vector3 origin;
		if ( Droid )
		{
			// 4A11C3 / 4A11E9. Emitter coordinates are in actor space.
			float sign = second ? -1 : 1;
			origin = WorldPosition + (DroidKind == 3
				? side * (sign * 1.3f) + Facing * 4.84f + Vector3.Up * 5.9f
				: side * (sign * 2) + Facing * 1.83f + Vector3.Up * 4.75f) * PcMeshes.Scale;
		}
		else origin = Beast ? WorldPosition + (side + Facing * 2 + Vector3.Up * 3.7f) * PcMeshes.Scale : Muzzle;
		var aim = (AimPoint( target ) - origin).EulerAngles;
		float spread = 1 + ActorIndex % 4;
		aim.yaw += (Encounter.Roll() * 2 - 1) * spread;
		aim.pitch += (Encounter.Roll() * 2 - 1) * spread;
		if ( Standalone && !Beast )
		{
			if ( !ImperialTargets.Hostile( target, this ) ) return;
			var point = AimPoint( target );
			if ( AllyInLane( origin, origin + aim.Forward * (point - origin).Length, target ) || AllyInLane( Eye, point, target ) )
			{
				FindLane( target, point );
				return;
			}
			if ( !EchoPursuit.Clear( this, origin, target, point ) ) return;
		}
		// 4A115C, 4A11C3, 4A11E9 and 4A1445 trace from actor XY at
		// the selected emitter height before applying the lateral offset.
		float sightZ = DroidKind == 3 ? 5.9f : DroidKind == 4 ? 4.75f : 3.75f;
		if ( Math.Abs( aim.pitch ) > 45 || !(CityTroop
			? EchoPursuit.Clear( this, WorldPosition + Vector3.Up * (sightZ * PcMeshes.Scale), target, AimPoint( target ) )
			: Clear( target )) )
		{
			Enter( Mode.Chase );
			return;
		}
		Attacks++;
		if ( Beast )
		{
			var trace = Scene.Trace.Ray( origin, origin + aim.Forward * 60 )
				.IgnoreGameObjectHierarchy( GameObject ).Run();
			if ( trace.Hit ) Encounter.Impact( GameObject, trace.GameObject, origin, trace.EndPosition, 50 );
		}
		else if ( CityTroop )
		{
			// 4A1601..4A1749. Sound and noise precede the class-zero launch.
			Encounter.PatrolSound( 53, WorldPosition, .8f + .4f * Encounter.Roll(), 25000 );
			if ( !Droid ) Encounter.Noise( WorldPosition, 8100 );
			Encounter.Fire( GameObject, origin, aim.Forward, 200, BoltDamage, 30, 5, EchoEncounter.ShotKind.Train );
		}
		else
		{
			Encounter.Play( Cue.Shot, origin );
			Encounter.Fire( GameObject, origin, aim.Forward, damage: BoltDamage );
			if ( !Droid ) Encounter.Noise( WorldPosition, 8100, Standalone );
		}
	}

	BBox MovementBounds
	{
		get
		{
			float radius = Beast ? 17 : 11;
			return new BBox( new Vector3( -radius, -radius, 10 ), new Vector3( radius, radius, Beast ? 86 : DroidKind == 3 ? 96 : DroidKind == 4 ? 72 : 66 ) );
		}
	}

	bool Advance( Vector3 forward, float dt )
	{
		return EchoPursuit.Advance( this, MovementBounds, forward * dt * (Beast ? 3.5f : 5f) * PcMeshes.Scale );
	}

	protected override void OnFixedUpdate()
	{
		if ( rig == null && !Standalone && !Networking.IsHost ) BindMapProxy();
		if ( rig == null ) return;
		if ( bank is { Retired: true } && Time.Now >= retryAt )
		{
			retryAt = Time.Now + 1;
			var next = TroopBank.ResolveTroop( MenuPath, out var replacement );
			if ( rig.Rebind( replacement, joints ) )
			{
				bank = next;
				rig = replacement;
				settled = false;
				if ( Networking.IsHost && Encounter.IsValid() ) Encounter.RefreshShots( next );
			}
		}
		if ( !Networking.IsHost )
		{
			Clip( (Move)Playback );
			frame = SampleFrame;
			elapsed += Time.Delta;
			Pose();
			var hull = GetComponent<BoxCollider>( true );
			if ( hull.IsValid() && hull.Enabled != (Health > 0) ) hull.Enabled = Health > 0;
			return;
		}
		if ( !Encounter.IsValid() ) return;
		float dt = Time.Delta;
		if ( !Standalone && !Encounter.CombatPlayer.IsValid() && Health > 0 )
		{
			target = null;
			awake = alerted = false;
			if ( mode is Mode.Aim or Mode.Chase or Mode.Attack ) Enter( Mode.Idle );
		}
		// 4A04C9..4A04F0 precedes state dispatch, including idle polling.
		// Leave damage/death processing intact on loss of the active region.
		if ( CityTroop && Health > 0 && !(Level < 25 ? freighter.IsValid() && freighter.Linked( Dfob ) : sewer.IsValid() && sewer.Linked( Dfob )) )
		{
			target = null;
			awake = false;
			return;
		}
		if ( InitialPursuit && Health > 0 )
		{
			InitialPursuit = false;
			if ( mode == Mode.Idle && !ImperialTargets.IgnorePlayers && EchoEncounter.Living( Encounter.CombatPlayer ) )
			{
				target = Encounter.CombatPlayer;
				awake = true;
				mode = Mode.Chase;
				Clip( Move.Walk );
			}
		}
		if ( Standalone && report.Enemy != null && !report.Current( this ) && mode == Mode.Idle )
			sidestepUntil = 0;
		if ( frozen > 0 && Health > 0 )
		{
			frozen -= dt;
			if ( frozen <= 0 ) Enter( ImperialTargets.Hostile( target, this ) ? Mode.Aim : Mode.Idle );
			return;
		}
		timer -= dt;
		if ( mode == Mode.Die )
		{
			CheckDrop();
			if ( timer <= 0 ) FinishDeath();
			else Animate( dt );
			return;
		}
		if ( mode == Mode.Hurt )
		{
			if ( timer <= 0 ) { SelectTarget(); Enter( Alive( target ) ? Mode.Aim : Mode.Idle ); }
			Animate( dt );
			return;
		}
		bool teamwork = Standalone && !Beast;
		if ( teamwork ) Coordinate();
		if ( FootSoldier )
		{
			Encounter.CheckWalkerTraffic();
			if ( YieldToWalker( dt ) ) { Animate( dt ); return; }
		}
		if ( mode == Mode.Idle )
		{
			if ( teamwork && report.Enemy.IsValid() )
			{
				if ( !Investigate( dt ) ) Enter( Mode.Idle );
				Animate( dt );
				return;
			}
			if ( teamwork && Droid && move == Move.Walk ) Clip( Move.Idle );
			if ( timer <= 0 )
			{
				SelectTarget();
				if ( Alive( target ) )
				{
					if ( !Beast )
					{
						Encounter.Noise( WorldPosition, 8100, Standalone );
						Encounter.TroopAlert( this, target );
					}
					Enter( Near ? Mode.Chase : Mode.Aim );
				}
				else if ( FootSoldier )
				{
					timer = 1.5f;
					alerted = false;
				}
				else Enter( Mode.Idle );
			}
			if ( FootSoldier && mode == Mode.Idle ) IdleMarch( dt );
			Animate( dt );
			return;
		}
		if ( teamwork && ImperialTargets.Hostile( target, this ) )
		{
			if ( Time.Now >= nextLane )
			{
				var point = AimPoint( target );
				if ( AllyInLane( Eye, point, target ) ) FindLane( target, point );
				else nextLane = Time.Now + .2f;
			}
			if ( MoveToLane( dt ) ) { Animate( dt ); return; }
		}
		if ( Beast || !ImperialTargets.Hostile( target, this ) ) SelectTarget();
		else if ( timer <= 0 && !Clear( target ) ) SelectTarget( target );
		if ( !Alive( target ) ) { Enter( Mode.Idle ); return; }

		var flat = (target.WorldPosition - WorldPosition).WithZ( 0 );
		float distance = flat.LengthSquared / 144;
		float dot = FootSoldier && mode == Mode.Chase ? Facing.Dot( flat.Normal ) :
			EchoPursuit.Turn( this, Facing, flat, Beast || Droid || mode != Mode.Attack, dt );
		if ( mode == Mode.Chase )
		{
			bool moved = FootSoldier ? March( target.WorldPosition, dt ) :
				teamwork && leader != null && leader.target == target ? TeamStep( flat, dt ) :
				teamwork && HasTeam ? SupportedStep( Facing, dt ) : Advance( Facing, dt );
			if ( !moved && !FootSoldier ) timer = 0;
		}
		if ( timer <= 0 )
		{
			if ( mode == Mode.Attack )
			{
				if ( distance > CloseSquared ) Enter( Mode.Chase );
				else timer = 0.1f + Encounter.Roll() * 0.5f;
			}
			else if ( dot > 0.98f )
			{
				// 4A0D1E, 4A0E3F and 4A0E91 use 428F90 (planar) before
				// attacking. Class zero performs its sight trace at the shot.
				if ( EchoPursuit.CanEngage( mode == Mode.Aim, distance, FarSquared ) &&
					(CityTroop ? Encounter.PatrolRange( flat ) : Clear( target )) )
					Enter( Mode.Attack );
				else if ( mode == Mode.Chase && (distance > SightSquared || !Near) ) Enter( Mode.Aim );
			}
		}
		Animate( dt );
	}
}

// The root component also owns the native GameManager cleanup callback.
// Menu joints are local. Reconstruct them once on clients, including late joins.
public sealed class TroopCorpse : Component
{
	[Property, Sync( SyncFlags.FromHost )] public string MenuPath { get; set; }
	[Property, Sync( SyncFlags.FromHost )] public float Frame { get; set; }
	[Property, Sync( SyncFlags.FromHost )] public bool Beast { get; set; }
	bool attached;

	protected override void OnUpdate()
	{
		if ( attached || Networking.IsHost || Scene.IsEditor || string.IsNullOrEmpty( MenuPath ) ) return;
		TroopBank.ResolveTroop( MenuPath, out var rig );
		if ( rig == null ) return;
		EchoCombat.ApplyPose( rig, rig.Attach( GameObject, true ), Move.Die, Frame, Beast );
		attached = true;
	}
}
