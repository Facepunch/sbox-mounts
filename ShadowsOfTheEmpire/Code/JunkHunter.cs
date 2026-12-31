using Sandbox;
using System;
using System.Linq;
using static ShadowsOfTheEmpire.LevelData;

namespace ShadowsOfTheEmpire;

public sealed class JunkHunter : Component, Component.IDamageable
{
	[Property] public bool Standalone { get; set; }
	[Sync( SyncFlags.FromHost )] int MenuMove { get; set; }
	[Sync( SyncFlags.FromHost )] float MenuFrame { get; set; }
	[Sync( SyncFlags.FromHost )] int MenuMotor { get; set; }
	[Sync( SyncFlags.FromHost )] bool MenuSpray { get; set; }
	MenuPursuit hunt;
	HunterSensor sensor;
	MenuActorBank menuBank;
	Component attacker;
	float retaliation;
	Vector3 waypoint;
	internal void HearShot( Component shooter, Vector3 point )
	{
		if ( Standalone && sensor.IsValid() && sensor.CombatReady && !hunt.Seen &&
			(point - WorldPosition).LengthSquared <= 8100*Unit*Unit && ImperialTargets.Hostile( shooter, sensor ) )
			hunt.Hear( shooter, point );
	}

	bool NoTarget => Standalone ? !hunt.Enemy.IsValid() : ImperialTargets.IgnorePlayers;

	const float Unit = PcMeshes.Scale;
	const float Step = .02f;
	enum Action { Walk = 0, Die = 3, Done, Shoot, Hurt, Turn, Wait, Rise, Intro, Fall = 13, Retreat = 16 }
	Action state;
	Move move;
	Hunter source;
	OrdMotion motion;
	NpcFx.Channel mechanism, repeater;
	bool spraying;
	internal bool Spraying => spraying;
	internal int Motor => state switch
	{
		Action.Walk => 1, Action.Retreat => 2, Action.Turn => 3, Action.Shoot when clock > 30 => 3, _ => 0
	};
	internal void Drive( int kind, bool flame )
	{
		if ( flame ) repeater.Update( 55, WorldPosition + WorldRotation * new Vector3( -2.37f, 4.6f, 4.82f ) * Unit, 1, 28000 );
		else repeater.Stop();
		if ( kind == 0 ) mechanism.Stop();
		else if ( kind == 3 ) mechanism.Update( 11, WorldPosition, 2, 22000 );
		else mechanism.Update( 20, WorldPosition, kind == 1 ? 1 : 1.5f, 27000 );
	}

	void Cue( int id, float pitch = 1, int volume = 32000 ) =>
		NpcFx.SoundAt( Standalone ? this : motion, id, WorldPosition, pitch, volume );
	SoundHandle music;
	JunkPath path;
	GameObject[] bones;
	PlayerController player;
	EchoEncounter combat;
	WeaponBank weapons;
	int node, destination, escape = -1, clock, burst;
	float frame, elapsed, cooldown, pending, retreatDamage, hurtTime, jumpTime, duration;
	Vector3 takeoff;
	bool jump;
	public float MaxHealth => 500 + 250 * (3 - 1);
	[Sync( SyncFlags.FromHost )] public float Health { get; private set; }
	public bool Complete => state == Action.Done;

	protected override void OnStart()
	{
		if ( Standalone )
		{
			if ( !MountedNpc.IsGameplay( Scene ) ) return;
			menuBank = MenuActorBank.Current( "ig88" );
			source = menuBank?.Hunter;
			if ( source == null ) { if ( Networking.IsHost ) GameObject.Destroy(); return; }
			GetComponent<ModelRenderer>().Enabled = false;
			bones = source.Rig.Attach( GameObject, true );
			if ( !Networking.IsHost ) return;
			combat = EchoEncounter.Join( this, TroopBank.Current() );
			if ( !combat.IsValid() ) { GameObject.Destroy(); return; }
			combat.OrdUsers++;
			combat.MenuHunters++;
			weapons = WeaponBank.Current;
			Health = MaxHealth;
			AddHull();
			sensor = GetComponent<HunterSensor>();
			sensor.Bind( this, source.Height * Unit );
			Set( Action.Wait, Move.Idle, 0 );
			Animate( 0 );
			return;
		}
		if ( Scene.IsEditor || !Networking.IsHost ) return;
		if ( !BindRig() ) throw new System.IO.InvalidDataException( "Missing DATA10 boss bank" );
		path = new JunkPath( source.Graph );
		combat = EchoEncounter.Join( this, TroopBank.Current() );
		combat.OrdUsers++;
		weapons = WeaponBank.Current;
		node = destination = path.Closest( new Vector3( -62.65f, 13.77f, 17.58f ) );
		WorldPosition = source.Graph[node].Position * Unit;
		Health = MaxHealth;
		Set( Action.Intro, Move.Idle, 0 );
		Animate( 0 );
		motion = OrdMotion.Create( this );
		music = EchoEncounter.StartMusic( "12" );
	}

	bool BindRig()
	{
		var mount = Sandbox.Mounting.Directory.Get( "sote" );
		if ( mount?.GetByPath( "mount://sote/maps/ord_mantell_junk.scene" ) is not JunkLevel level ||
			level.Hunter == null ) return false;
		source = level.Hunter;
		bones = source.Rig.Attach( GameObject, false );
		AddHull();
		return true;
	}

	void AddHull()
	{
		var shape = GameObject.AddComponent<HullCollider>( false );
		shape.Radius = source.Radius * Unit;
		shape.Height = source.Height * Unit;
		shape.Center = Vector3.Up * (shape.Height * .5f);
		shape.Enabled = true;
	}

	internal void Publish( OrdMotion state ) => state.Publish( this, (int)move, frame );

	internal void RestorePose( Transform pose, int clip, float at, float health, bool done )
	{
		Health = health;
		if ( done )
		{
			state = Action.Done;
			if ( bones != null ) GetComponent<HullCollider>().Enabled = false;
			GameObject.Enabled = false;
			return;
		}
		if ( source == null && !BindRig() ) return;
		WorldTransform = pose;
		move = (Move)clip;
		frame = at;
		Animate( 0 );
	}

	Vector3 Target => Standalone ? hunt.Last : player.WorldPosition + Vector3.Up * (player.CurrentHeight * .5f);
	Vector3 Delta => Standalone ? (hunt.Last - WorldPosition) / Unit : (player.WorldPosition - WorldPosition) / Unit;
	Vector3 Heading => WorldRotation.Left;
	Vector3 Goal => Standalone ? waypoint : source.Graph[destination].Position;
	Vector3 Position => WorldPosition / Unit;
	bool Visible()
	{
		var origin = WorldPosition + WorldRotation * (move == Move.Flame ? new Vector3( -2.37f, 4.6f, 1.82f ) : new Vector3( 1.25f, 3.5f, 2.75f )) * Unit;
		if ( Standalone ) return Math.Abs( Delta.z ) <= 50 && hunt.Seen && Facing >= .5f && EchoPursuit.Clear( this, origin, hunt.Enemy, Target );
		var hit = Scene.Trace.Ray( origin, Target ).IgnoreGameObjectHierarchy( GameObject ).Run();
		return (!hit.Hit || hit.GameObject == player.GameObject) && Facing >= .5f;
	}
	float Facing => Vector3.Dot( Heading, Delta.WithZ( 0 ).Normal );

	void Set( Action next, Move clip, int ticks )
	{
		if ( next == Action.Hurt ) Cue( 27 );
		if ( next == Action.Rise && state != Action.Rise ) Cue( 25, .8f );
		if ( clip == Move.Land ) Cue( 16 );
		state = next;
		clock = ticks;
		move = clip;
		frame = 0;
	}

	// Only the menu actor smooths changes of pose. The simulation frame
	// below still restarts on every state entry and gates Fire unchanged.
	const float MenuBlend = .1f;
	Rotation[] blendFrom;
	Vector3 blendRoot;
	Move displayed;
	float displayFrame, blendTime;
	bool posed;

	void Animate( float dt )
	{
		var rig = source.Rig;
		float rate = move switch { Move.Walk => 45, Move.Idle or Move.Attack or Move.Flame => 35, _ => 25 };
		frame += dt * rate;
		var heights = rig.Heights[move];
		if ( heights.Length > 1 && move is Move.Walk or Move.Idle ) frame %= heights.Length - 1;
		float at = Math.Min( frame, heights.Length - 1 );
		if ( Standalone && posed && displayed == move && move is Move.Attack or Move.Flame )
			at = Math.Min( displayFrame + dt * rate, heights.Length - 1 );
		Pose( at, dt );
	}

	void Pose( float at, float dt )
	{
		var rig = source.Rig;
		var root = Rig.Blend( rig.Heights[move], at );
		var keys = rig.Clips[move];
		float weight = 1;
		if ( Standalone )
		{
			if ( posed && displayed != move )
			{
				// Capture the actual intermediate pose if a turn, hit or new
				// attack interrupts a transition. Never modify the shared rig.
				blendFrom ??= new Rotation[bones.Length];
				blendRoot = bones[0].LocalPosition;
				for ( int i = 0; i < bones.Length; i++ ) blendFrom[i] = bones[i].LocalRotation;
				blendTime = MenuBlend;
			}
			displayed = move;
			displayFrame = at;
			posed = true;
			if ( blendTime > 0 )
			{
				blendTime = Math.Max( 0, blendTime - dt );
				weight = 1 - blendTime / MenuBlend;
				root = Vector3.Lerp( blendRoot, root, weight );
			}
		}
		bones[0].LocalPosition = root;
		for ( int i = 0; i < bones.Length; i++ )
		{
			if ( keys[i] == null ) continue;
			var target = Rig.Rotate( Rig.BlendAngles( keys[i], at ) );
			bones[i].LocalRotation = weight < 1 ? Rotation.Slerp( blendFrom[i], target, weight ) : target;
		}
	}

	void Attack()
	{
		Set( Action.Shoot, Delta.Length < 20 ? Move.Flame : Move.Attack, (int)(30 + combat.Roll() * 30) );
	}

	void Fire()
	{
		if ( Standalone && !hunt.Seen ) return;
		if ( Delta.z is < -50 or > 50 || Facing <= .5f ) return;
		bool flame = move == Move.Flame;
		if ( frame < source.Rig.Heights[move].Length - 1 ) return;
		var offset = flame ? new Vector3( -2.37f, 4.6f, 4.82f ) : new Vector3( 1.25f, 3.5f, 3.75f );
		var origin = WorldPosition + WorldRotation * offset * Unit;
		var aim = (Target - origin).Normal;
		if ( flame )
		{
			spraying = true;
			combat.HunterFlame( weapons, GameObject, origin, aim );
			return;
		}
		cooldown -= Step;
		if ( cooldown > 0 ) return;
		burst = (burst + 1) % 9;
		cooldown = burst switch { 0 or 1 or 5 => .2f, 2 => .3f, 3 or 8 => .1f, 4 => .4f, 6 => .75f, _ => .34f };
		var spread = Rotation.From( new Angles( combat.Roll()*2-1, combat.Roll()*2-1, 0 ) );
		combat.Fire( GameObject, origin, Rotation.LookAt( aim ) * spread.Forward, 150, 15, 2 );
		NpcFx.Muzzle( motion.IsValid() ? motion : this, origin, .2f, .2f );
		NpcFx.SoundAt( Standalone ? this : motion, 83, origin, 1, 18000 );
	}

	void Choose( bool retreat )
	{
		if ( Standalone )
		{
			if ( !retreat && Visible() ) { Attack(); return; }
			escape = retreat ? 0 : -1;
			waypoint = retreat ? Position - Delta.WithZ( 0 ).Normal * 40 : Target / Unit;
			Set( Action.Turn, Move.Aim, 540 );
			return;
		}
		if ( retreat && escape < 0 )
		{
			escape = (int)(combat.Roll() * (source.Graph.Length - 1));
			if ( (source.Graph[escape].Position - Position).Length < 40 )
			{
				escape = -1;
				return;
			}
		}
		int target = retreat ? escape : path.Closest( Target / Unit, Scene, player.GameObject );
		int next = path.Next( node, target );
		if ( next == node )
		{
			escape = -1;
			if ( Visible() ) Attack();
			else Set( Action.Wait, Move.Idle, 30 );
			return;
		}
		destination = next;
		foreach ( var edge in source.Graph[node].Links )
			if ( edge.Target == next ) jump = (edge.Flags & 1) != 0;
		Set( Action.Turn, Move.Aim, 540 );
	}

	void Turn()
	{
		var dir = (Goal - Position).WithZ( 0 );
		float angle = MathF.Atan2( Vector3.Cross( Heading, dir ).z, Vector3.Dot( Heading, dir ) ) * (180 / MathF.PI);
		if ( MathF.Abs( angle ) > 12 && --clock > 0 )
		{
			WorldRotation = Rotation.FromYaw( Math.Sign( angle ) * 12 ) * WorldRotation;
			return;
		}
		WorldRotation = Rotation.FromYaw( angle ) * WorldRotation;
		if ( jump )
		{
			takeoff = Position;
			duration = Math.Clamp( (Goal - Position).WithZ( 0 ).Length * .1f, .5f, 4 );
			jumpTime = 0;
			Set( Action.Rise, Move.TakeOff, 10 );
		}
		else if ( escape >= 0 ) Set( Action.Retreat, Move.Walk, (int)(180 + combat.Roll()*180) );
		else Set( Action.Walk, Move.Walk, (int)(30 + combat.Roll()*30) );
	}

	void Travel()
	{
		var delta = Goal - Position;
		if ( Standalone )
		{
			bool fleeing = state == Action.Retreat;
			if ( !fleeing && Visible() ) { Attack(); return; }
			float ground = WorldPosition.z;
			var stride = delta.WithZ( 0 ).Normal * ((fleeing ? 24 : 12) * Step * Unit);
			if ( delta.WithZ( 0 ).Length < 1 || clock <= 0 ||
				!hunt.Advance( this, stride, source.Radius * Unit, source.Height * Unit, ref ground, combat, Goal * Unit ) )
			{
				escape = -1;
				Set( Action.Wait, Move.Idle, 10 );
			}
			return;
		}
		if ( jump )
		{
			jumpTime += Step;
			float t = Math.Min( jumpTime / duration, 1 );
			float apex = Math.Max( takeoff.z, Goal.z ) + 4;
			float rise = MathF.Sqrt( apex - takeoff.z );
			float drop = MathF.Sqrt( apex - Goal.z );
			float y = rise - t * (rise + drop);
			WorldPosition = Vector3.Lerp( takeoff, Goal, t ).WithZ( apex - y*y ) * Unit;
			if ( state == Action.Rise && apex - Position.z < .5f ) Set( Action.Fall, Move.Fall, 120 );
			else if ( move == Move.TakeOff && jumpTime >= .5f ) Set( Action.Rise, Move.Rise, 0 );
			if ( t < 1 ) return;
			Set( Action.Wait, Move.Land, 0 );
		}
		else
		{
			float speed = state == Action.Retreat ? 24 : 12;
			if ( delta.WithZ( 0 ).Length > speed * Step )
			{
				var next = Position + delta.WithZ( 0 ).Normal * (speed * Step);
				var floor = Scene.Trace.Ray( (next + Vector3.Up*8.5f)*Unit, (next - Vector3.Up*100)*Unit )
					.IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( player.GameObject ).Run();
				WorldPosition = floor.Hit ? floor.EndPosition : next * Unit;
				return;
			}
			WorldPosition = Goal * Unit;
		}
		node = destination;
		jump = false;
		if ( node == escape ) escape = -1;
		if ( move != Move.Land ) Choose( escape >= 0 );
	}

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || !combat.IsValid() || state is Action.Intro or Action.Die or Action.Done ||
			hit.Attacker == GameObject || !float.IsFinite( hit.Damage ) || hit.Damage <= 0 ) return;
		combat.HitEffect( hit );
		if ( Standalone && hit.Attacker.IsValid() && !ImperialTargets.IgnoredSource( hit.Attacker ) )
		{
			attacker = hit.Attacker.GetComponentInParent<IDamageable>() as Component;
			retaliation = Time.Now + 4;
		}
		pending = Math.Max( pending, hit.Damage * 1.4f );
	}

	void Tick()
	{
		spraying = false;
		hurtTime -= Step;
		if ( pending > 0 )
		{
			float damage = Math.Min( pending, 30 );
			pending = 0;
			Health = Math.Max( 0, Health - damage );
			retreatDamage += damage;
			if ( Health < 1 )
			{
				Health = 0;
				Set( Action.Die, Move.Die, 120 );
			}
			else if ( !NoTarget && state is not (Action.Rise or Action.Fall) )
			{
				if ( retreatDamage >= 100 && escape < 0 )
				{
					retreatDamage = 0;
					if ( !Standalone ) node = path.Closest( Position );
					Choose( true );
				}
				else if ( hurtTime <= 0 && Delta.Length < 30 && state != Action.Retreat && combat.Roll() > Health / MaxHealth )
				{
					hurtTime = 4;
					Set( Action.Hurt, Move.Hurt, 0 );
				}
			}
		}
		// Finish physical jumps and death. Discard an interrupted attack.
		if ( NoTarget && state is not (Action.Die or Action.Rise or Action.Fall) )
		{
			if ( state != Action.Wait || move != Move.Idle ) Set( Action.Wait, Move.Idle, 0 );
			Animate( Step );
			return;
		}
		switch ( state )
		{
			case Action.Intro:
				Cue( 41, Game.Random.Float( .5f, 1.5f ), 27000 );
				Choose( false );
				break;
			case Action.Turn: Turn(); break;
			case Action.Walk:
			case Action.Retreat:
				if ( --clock <= 40 && state == Action.Walk && Delta.Length < 10 && (!Standalone || Visible()) ) Attack();
				else if ( clock <= 0 && Delta.Length <= 30 && Visible() && (state == Action.Walk || combat.Roll() > .8f) ) Attack();
				else Travel();
				break;
			case Action.Rise:
			case Action.Fall: Travel(); break;
			case Action.Wait:
				if ( move == Move.Idle && clock == 30 ) Cue( 41, Game.Random.Float( .5f, 1.5f ), 27000 );
				if ( --clock <= 0 )
				{
					if ( !Standalone && Delta.Length < 10 || Visible() ) Attack();
					else Choose( escape >= 0 );
				}
				break;
			case Action.Shoot:
				if ( (--clock <= 40 || Standalone) && !Visible() ) Choose( escape >= 0 );
				else if ( clock <= 0 )
				{
					if ( Delta.Length <= 20 ) Attack();
					else Choose( escape >= 0 );
				}
				else Fire();
				break;
			case Action.Hurt:
				if ( hurtTime <= 0 )
				{
					if ( Visible() ) Attack();
					else Choose( false );
				}
				break;
			case Action.Die:
				if ( --clock == 110 )
				{
					Cue( 17, .8f );
					Cue( 17, .8f );
				}
				if ( clock <= 0 )
				{
					state = Action.Done;
					GetComponent<HullCollider>().Enabled = false;
					if ( Standalone ) { GameObject.Destroy(); return; }
					GameObject.Enabled = false;
				}
				break;
		}
		Animate( Step );
	}

	protected override void OnFixedUpdate()
	{
		if ( Scene.IsEditor || source == null || Complete ) return;
		if ( Standalone )
		{
			if ( menuBank?.Hunter == null )
			{
				menuBank = MenuActorBank.Current( "ig88" );
				if ( menuBank?.Hunter == null || !source.Rig.Rebind( menuBank.Hunter.Rig, bones ) ) return;
				source = menuBank.Hunter;
				if ( Networking.IsHost ) weapons = WeaponBank.Current;
			}
			if ( !Networking.IsHost )
			{
				move = (Move)MenuMove;
				Pose( Math.Clamp( MenuFrame, 0, source.Rig.Heights[move].Length - 1 ), Time.Delta );
				Drive( MenuMotor, MenuSpray );
				return;
			}
			if ( Time.Now >= retaliation || !ImperialTargets.Hostile( attacker, sensor ) ) attacker = null;
			if ( Health > 0 ) hunt.Update( sensor, WorldPosition + Vector3.Up * (source.Height * Unit * .5f), attacker, 50*Unit );
		}
		else
		{
			if ( !Networking.IsHost ) return;
			if ( !player.IsValid() ) player = Scene.GetAllComponents<PlayerController>().FirstOrDefault();
			if ( !player.IsValid() )
			{
				spraying = false;
				Drive( 0, false );
				if ( motion.IsValid() ) motion.Silence();
				return;
			}
		}
		elapsed += Time.Delta;
		while ( elapsed >= Step && !Complete ) { elapsed -= Step; Tick(); }
		// The last tick disables the local boss. OrdMotion outlives it and
		// must publish Done for the current guest and subsequent joins.
		if ( motion.IsValid() ) Publish( motion );
		if ( Complete ) return;
		if ( Standalone )
		{
			sensor.Health = Health;
			MenuMove = (int)move;
			MenuFrame = displayFrame;
			MenuMotor = Motor;
			MenuSpray = spraying;
		}
		Drive( Motor, spraying );
	}

	protected override void OnDisabled() => Drive( 0, false );

	protected override void OnDestroy()
	{
		Drive( 0, false );
		if ( motion.IsValid() ) motion.GameObject.Destroy();
		motion = null;
		music?.Stop();
		music = null;
		if ( Standalone && combat.IsValid() ) combat.MenuHunters--;
		if ( combat.IsValid() ) combat.LeaveHunter( GameObject );
		hunt = default;
		attacker = null;
		sensor = null;
		menuBank = null;
		source = null;
		bones = null;
		blendFrom = null;
		combat = null;
		player = null;
		path = null;
		weapons = null;
	}
}

// The authored JunkHunter remains an ordinary mission component.
public sealed class HunterSensor : MountedNpc, Component.IDamageable
{
	JunkHunter actor;
	protected override void OnStart() { }
	internal override bool CombatReady => actor.IsValid() && actor.Health > 0;
	internal void Bind( JunkHunter owner, float height )
	{
		actor = owner;
		MaxHealth = Health = owner.MaxHealth;
		RegisterActor( height );
	}
	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( CombatReady ) ((IDamageable)actor).OnDamage( hit );
	}
}

public sealed partial class EchoEncounter
{
	// The map owns this actor, but menu actors and weapons can share the
	// scene encounter. Release only the departing hunter’s live shots.
	internal void LeaveHunter( GameObject owner )
	{
		OrdUsers--;
		foreach ( ref var shot in pool.AsSpan() )
			if ( ReferenceEquals( shot.Owner, owner ) ) shot.Release();
		if ( projectiles == null ) return;
		foreach ( ref var shot in projectiles.AsSpan() )
			if ( ReferenceEquals( shot.Owner, owner ) ) shot.Release();
	}
}
