using System;
using Sandbox.Npcs;

namespace Source1.Hl2;

/// <summary>
/// npc_rollermine: a physics ball that rolls at its target, opens its spikes while hunting, hops as the spikes open and
/// shocks what it hits, then explodes when destroyed. Sounds are the game's NPC_RollerMine sound scripts. It has no
/// movement layer: one that walks on the ground would hold its body still whenever it touches the floor.
/// </summary>
[Title( "HL2 Rollermine" )]
[Category( "Half-Life 2" )]
[Alias( "Source1.Hl2Rollermine", "Hl2Rollermine" )]
public sealed class Rollermine : BaseNpc, Component.ICollisionListener
{
	/// <summary>Initial angular acceleration in degrees per second squared.</summary>
	[Property, Group( "Balance" )] public float RollAcceleration { get; set; } = 1200;

	/// <summary>Speed at which the mine rebounds after shocking a hostile.</summary>
	[Property, Group( "Balance" )] public float ReboundSpeed { get; set; } = 600f;

	/// <summary>Damage to anything damageable it hits.</summary>
	[Property, Group( "Balance" )] public float ContactDamage { get; set; } = 10;

	/// <summary>Distance at which the rolling mine opens its spikes.</summary>
	[Property, Group( "Balance" )] public float OpenRange { get; set; } = 256f;

	[Property, Group( "Explosion" )] public float BlastRadius { get; set; } = 128f;
	[Property, Group( "Explosion" )] public float BlastDamage { get; set; } = 25f;

	/// <summary>Angular speed above the 90 degree per second dead zone for maximum rolling pitch.</summary>
	[Property, Group( "Sound" )] public float PitchSpeedMax { get; set; } = 720;
	[Property, Group( "Sound" )] public float PitchMin { get; set; } = 0.6f;
	[Property, Group( "Sound" )] public float PitchMax { get; set; } = 1.6f;

	public Rigidbody Rigidbody { get; private set; }

	[Sync( SyncFlags.FromHost ), Change( nameof( OnHuntingChanged ) )] public bool IsHunting { get; private set; }

	const float ShockCooldown = 1.25f;
	TimeUntil _nextShock, _nextHop;
	string _mount;
	SoundHandle _rollSound;
	SoundEvent _roll, _rollSpikes, _openSpikes, _closeSpikes, _shock, _taunt;
	Model _closed, _spikes;
	bool _exploded;
	TimeUntil? _preDetonate;
	TimeUntil? _detonate;
	TimeUntil _stunned;
	float _stunDelay = 3;
	GameObject _target;
	TimeSince _charge;
	bool _taunted;

	// A ball has no steady forward, so it sees all round. It hunts players and their friends.
	public override string Faction => Factions.Monster;

	protected override void SetupRelationships()
	{
		SetRelationship( Factions.Player, Disposition.Hostile );
		SetRelationship( Factions.Ally, Disposition.Hostile );
		SetRelationship( Factions.Citizen, Disposition.Hostile );
	}

	protected override async void OnStart()
	{
		base.OnStart();
		Senses.FieldOfView = 360f;
		Rigidbody = GetComponent<Rigidbody>();

		try
		{
			_mount = MountContent.Of( GameObject );
			var skill = await SkillData.Read( _mount );
			if ( !IsValid ) return;
			ContactDamage = skill.Get( "sk_rollermine_shock", ContactDamage );
			_stunDelay = skill.Get( "sk_rollermine_stun_delay", _stunDelay );
			_roll = Sounds.Sound( "NPC_RollerMine.Roll", _mount );
			_rollSpikes = Sounds.Sound( "NPC_RollerMine.RollWithSpikes", _mount );
			_openSpikes = Sounds.Sound( "NPC_RollerMine.OpenSpikes", _mount );
			_closeSpikes = Sounds.Sound( "NPC_RollerMine.CloseSpikes", _mount );
			_shock = Sounds.Sound( "NPC_RollerMine.Shock", _mount );
			_taunt = Sounds.Sound( "NPC_RollerMine.Taunt", _mount );
			var spikes = $"mount://{_mount}/models/roller_spikes.mdl.vmdl";
			if ( Sandbox.Mounting.Directory.Get( _mount )?.GetByPath( spikes ) is not null )
				_spikes = await ModelLoader.LoadAsync( spikes );
			if ( !IsValid ) return;
		}
		catch ( Exception e )
		{
			Log.Trace( $"Mounted rollermine: {e.Message}" );
		}
	}

	protected override void OnCarryStopped( GameObject carrier )
	{
		base.OnCarryStopped( carrier );
		if ( !Networking.IsHost || !Rigidbody.IsValid() ) return;

		// The mine rolls under physics both while carried and after release.
		Rigidbody.MotionEnabled = true;
		_stunned = _stunDelay;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		UpdateRollSound();
	}

	protected override void OnDestroy()
	{
		StopRollSound();
		base.OnDestroy();
	}

	// CNPC_RollerMine::IsValidEnemy reserves long-range sight for vehicles coming
	// towards the mine or stopped. A mine already in combat pursues farther on foot.
	GameObject FindTarget( out bool inVehicle )
	{
		var range = _target.IsValid() ? 800 : 300;
		var nearest = float.MaxValue;
		GameObject best = null;
		inVehicle = false;
		var hostiles = Senses.VisibleHostiles;
		for ( int i = 0; i < hostiles.Count; i++ )
		{
			var enemy = hostiles[i];
			if ( !IsLiveTarget( enemy ) ) continue;
			var delta = enemy.WorldPosition - WorldPosition;
			if ( delta.LengthSquared >= nearest ) continue;

			var vehicle = enemy.GetComponentInParent<BaseChair>()?.GetComponentInParent<Rigidbody>();
			if ( delta.LengthSquared >= range * range )
			{
				if ( !vehicle.IsValid() ) continue;
				if ( vehicle.Velocity.LengthSquared >= 100 && vehicle.Velocity.Dot( delta ) >= 0 ) continue;
			}

			nearest = delta.LengthSquared;
			best = enemy;
			inVehicle = vehicle.IsValid();
		}
		return best;
	}

	bool CanRoll => Rigidbody.IsValid() && Rigidbody.MotionEnabled && !PhysicsCarrier.IsValid() && _stunned <= 0 && !_detonate.HasValue;

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !NpcConVars.Enabled || !CanRoll || !_target.IsValid() ) return;

		// CRollerController applies angular acceleration, leaving traction and
		// momentum to physics. Counter-steer against the direction of travel.
		var direction = (_target.WorldPosition - WorldPosition).WithZ( 0 ).Normal;
		var travel = Rigidbody.Velocity.WithZ( 0 ).Normal;
		var torque = MathF.Min( 1 + _charge * 2, 5 );
		var axis = Vector3.Up.Cross( direction * torque - travel * 0.75f );
		Rigidbody.AngularVelocity += axis * RollAcceleration.DegreeToRadian() * Time.Delta;
	}

	void SetHunting( bool hunting, bool inVehicle = false )
	{
		if ( IsHunting == hunting ) return;
		IsHunting = hunting;
		if ( hunting ) Hop( inVehicle ? 256 : 128 );
		else _taunted = false;
	}

	void Hop( float speed )
	{
		if ( _nextHop > 0 || !Rigidbody.IsValid() || !Rigidbody.MotionEnabled ) return;
		Rigidbody.Velocity += Vector3.Up * speed;
		Rigidbody.AngularVelocity += Game.Random.VectorInCube( 400f.DegreeToRadian() );
		_nextHop = 2;
	}

	void OnHuntingChanged( bool before, bool hunting )
	{
		if ( Renderer.IsValid() && Renderer.Model.IsValid() && _spikes.IsValid() )
		{
			if ( hunting && Renderer.Model != _spikes ) _closed = Renderer.Model;
			var model = hunting ? _spikes : _closed;
			if ( model.IsValid() ) Renderer.Model = model;
		}

		if ( (hunting ? _openSpikes : _closeSpikes) is { } spikes ) GameObject.PlaySound( spikes );
		StopRollSound();
	}

	[Rpc.Broadcast]
	public void BroadcastTaunt()
	{
		if ( _taunt is not null ) GameObject.PlaySound( _taunt );
	}

	[Rpc.Broadcast]
	void BroadcastShock( Vector3 position )
	{
		if ( _shock is not null ) Sound.Play( _shock, position );
	}

	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( IsProxy || !IsHunting || !CanRoll || _nextShock > 0 ) return;

		var damageable = collision.Other.GameObject?.GetComponentInParent<IDamageable>();
		if ( damageable is not Component victim || victim.GameObject == GameObject ) return;
		if ( GetDisposition( victim.GameObject ) is not (Disposition.Hostile or Disposition.Fearful) ) return;

		_nextShock = ShockCooldown;
		_stunned = _stunDelay;
		var away = (GameObject.GetBounds().Center - victim.GameObject.GetBounds().Center).WithZ( 0 ).Normal;
		var rebound = away.WithZ( 0.75f ).Normal * ReboundSpeed;
		Rigidbody.Velocity = rebound;

		var damage = new DamageInfo { Damage = ContactDamage, Attacker = GameObject, Weapon = GameObject, Origin = WorldPosition, Position = collision.Contact.Point };
		damage.Tags.Add( "shock" );
		damageable.OnDamage( damage );
		BroadcastShock( collision.Contact.Point );
		if ( victim.IsValid() && damageable.Health > 0 && Npcs.IsPlayer( victim.GameObject ) )
			CreatureNpc.KnockbackPlayer( victim.GameObject, -rebound );
	}

	protected override void OnDamaging( Component.IDamageable.DamageEvent hit )
	{
		hit.Cancelled = true;
		var info = hit.DamageInfo;
		if ( !info.Tags.Has( DamageTags.Explosion ) && !info.Tags.Has( "burn" ) && !info.Tags.Has( "fire" ) )
			return;

		if ( info.Attacker?.GetComponent<Rollermine>() is not null )
		{
			Hop( 300 );
			_stunned = _stunDelay;
		}
		else if ( !_detonate.HasValue )
		{
			_preDetonate ??= Game.Random.Float( 0.1f, 0.5f );
		}
	}

	protected override void Think()
	{
		if ( _detonate.HasValue )
		{
			if ( _detonate.Value <= 0 ) Health = 0;
			return;
		}

		if ( _preDetonate.HasValue && _preDetonate.Value <= 0 )
		{
			_preDetonate = null;
			_detonate = 0.5f;
			if ( Rigidbody.IsValid() ) Rigidbody.Velocity += Vector3.Up * 300;
			if ( Sounds.Sound( "NPC_RollerMine.Hurt", _mount ) is { } sound ) GameObject.PlaySound( sound );
			return;
		}

		var inVehicle = false;
		var target = CanRoll ? FindTarget( out inVehicle ) : null;
		if ( target != _target )
		{
			_target = target;
			_charge = 0;
			_taunted = false;
		}

		if ( !_target.IsValid() )
		{
			if ( _nextShock <= 0 ) SetHunting( false );
			return;
		}

		var delta = _target.WorldPosition - WorldPosition;
		var distance = delta.Length;
		if ( !_taunted && distance <= 400 )
		{
			BroadcastTaunt();
			_taunted = true;
		}

		// End a missed charge and build up torque again on the next approach.
		var heading = Rigidbody.Velocity.Dot( delta );
		if ( !inVehicle && _charge > 1 && heading < 0 )
		{
			SetHunting( false );
			_charge = 0;
			return;
		}

		SetHunting( distance <= (inVehicle ? 400 : OpenRange), inVehicle );
		if ( inVehicle && distance < 300 && _charge > 1 && heading > 0 ) Hop( 300 );
	}

	protected override void OnDeath( Component.IDamageable.DeathEvent death )
	{
		if ( _exploded ) return;
		_exploded = true;
		EmitStimulus( StimulusKinds.Death, radius: 1024f, lifetime: 2f );
		foreach ( var collider in GetComponentsInChildren<Collider>() )
			collider.Enabled = false;

		var blast = new Explosion
		{
			Source = GameObject,
			Attacker = GameObject,
			Position = WorldPosition,
			Rotation = Rotation.Identity,
			Radius = BlastRadius,
			Damage = BlastDamage,
			Prefab = MountContent.Prefab( MountContent.Of( GameObject ), "explosion" )
		};
		if ( SourceWaterMap.IsUnderwater( Scene, WorldPosition ) ) blast.Spawn( applyDamage: false );
		else blast.Detonate( DamageTags.Explosion );
		GameObject.Destroy();
	}

	void PlayRollSound()
	{
		var sound = IsHunting ? _rollSpikes ?? _roll : _roll;
		if ( sound is null || (_rollSound.IsValid() && !_rollSound.IsStopped) ) return;
		_rollSound = GameObject.PlaySound( sound );
		if ( _rollSound.IsValid() ) _rollSound.Pitch = PitchMin;
	}

	void StopRollSound()
	{
		if ( _rollSound.IsValid() ) _rollSound.Stop();
		_rollSound = default;
	}

	void UpdateRollSound()
	{
		if ( !Rigidbody.IsValid() || !Rigidbody.MotionEnabled || Rigidbody.Sleeping || PhysicsCarrier.IsValid() )
		{
			StopRollSound();
			return;
		}
		PlayRollSound();
		if ( !_rollSound.IsValid() ) return;
		var t = MathX.Clamp( (Rigidbody.AngularVelocity.Length.RadianToDegree() - 90) / PitchSpeedMax, 0f, 1f );
		_rollSound.Pitch = MathX.Lerp( PitchMin, PitchMax, t );
	}
}
