using GoldSrc.HalfLife;

namespace GoldSrc.Nexon;

public sealed class ProtoPhobos : StudioMonster, Component.ICollisionListener
{
	const string Swing = "zbs_attack_justiceSwing", Wave = "zbs_attack_shockwave", Dash = "zbs_attack_mahadash";
	const float Meter = 39.37f;
	static readonly string[] Attacks = [Swing, Wave, Dash];
	static readonly float[] StartRanges = [5 * Meter, 3 * Meter, 20 * Meter];
	static readonly float[] Cooldowns = [5, 10, 20];
	readonly TimeUntil[] _ready = new TimeUntil[3];
	readonly HashSet<PlayerController> _dashHits = [];
	int _choice = -1, _dashSerial = -1;
	GameObject _enemy;
	bool _fadingIn;

	internal override string SpawnAction => "zbs_scene_appear";
	internal override string[] ExtraActions => [.. Attacks, SpawnAction];
	// The Studio boss takes damage without requesting a hit animation.
	internal override StudioSequence SelectFlinch( IDamageable.DamageEvent damage ) => null;
	internal override StudioSequence ChooseDeathSequence( ITagSet groups, Vector3 direction ) => Find( "head" );
	internal override void IdleMovement() => Movement?.Stop();

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Application.IsDedicatedServer || !Renderer.IsValid() || !Renderer.Model.IsValid() ) return;

		var appearing = Action == SpawnAction;
		if ( appearing != _fadingIn )
		{
			HalfLife.Gib.SetFadeEnabled( Renderer, appearing );
			_fadingIn = appearing;
		}
		if ( appearing ) Renderer.Attributes.Set( "StudioOpacity", (ActionTime / 3f).Clamp( 0, 1 ) );
	}

	internal override GameObject FindVisibleEnemy()
	{
		if ( IsLiveTarget( _enemy ) ) return _enemy;
		// Studio bosses acquire the nearest living player within the block's search radius.
		var nearest = 25 * Meter;
		_enemy = null;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( !IsLiveTarget( player.GameObject ) ) continue;
			var distance = Renderer.WorldPosition.Distance( PlayerCenter( player ) );
			if ( distance > nearest ) continue;
			nearest = distance;
			_enemy = player.GameObject;
		}
		return _enemy;
	}

	internal override void Engage( GameObject target )
	{
		if ( _choice < 0 )
		{
			// Pick once among ready attacks, then approach to that attack's starting distance.
			var available = 0;
			for ( int i = 0; i < Attacks.Length; i++ )
				if ( _ready[i] <= 0 && Game.Random.Int( 1, ++available ) == 1 ) _choice = i;
		}
		base.Engage( target );
	}

	internal override float AttackRange => _choice < 0 ? 0 : (int)StartRanges[_choice];
	internal override Vector3 AimAt( GameObject target ) => target.GetComponent<PlayerController>() is { } player ? PlayerCenter( player ) : base.AimAt( target );
	internal override Vector3 AttackOrigin => Renderer.WorldPosition;
	internal override bool CanHit( GameObject target, Vector3 position ) => _choice >= 0;

	internal override void BeginAttack( GameObject target )
	{
		var facing = (target.WorldPosition - WorldPosition).WithZ( 0 );
		if ( facing.LengthSquared > 0 ) WorldRotation = Rotation.LookAt( facing );
		_ready[_choice] = Cooldowns[_choice];
		var sequence = Find( Attacks[_choice] );
		_choice = -1;
		AttackWith( target, sequence );
	}

	internal override float[] StrikeTimes( StudioSequence attack ) => attack.Name switch
	{
		Swing => [0.53f], Wave => [2.13f], Dash => [0.5f], _ => []
	};

	internal override void Strike()
	{
		if ( Action == Dash )
		{
			if ( !IsLiveTarget( _enemy ) ) return;
			_dashHits.Clear();
			_dashSerial = ActionSerial;
			var direction = (_enemy.WorldPosition - WorldPosition).WithZ( 0 ).Normal;
			Launch( GetComponent<Rigidbody>().Velocity + direction * 800 + Vector3.Up * 200 );
			return;
		}

		var swing = Action == Swing;
		var radius = (swing ? 6 : 7) * Meter;
		var bottom = WorldPosition.z + 0.5f * Meter;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( !IsLiveTarget( player.GameObject ) ) continue;
			var bounds = player.Body.GetWorldBounds();
			if ( bounds.Mins.z > bottom + 3 * Meter || bounds.Maxs.z < bottom ) continue;
			if ( bounds.ClosestPoint( AttackOrigin ).DistanceSquared( AttackOrigin ) > radius * radius ) continue;
			var direction = (player.WorldPosition - AttackOrigin).WithZ( 0 ).Normal;
			if ( swing && WorldRotation.Forward.Dot( direction ) < 0.5f ) continue;
			Hurt( player, swing ? 10 : 25 );
		}
	}

	static Vector3 PlayerCenter( PlayerController player ) => player.WorldPosition + Vector3.Up * player.CurrentHeight * 0.5f;

	void Hurt( PlayerController player, float amount )
	{
		player.GameObject.GetComponentInParent<IDamageable>()?.OnDamage( new DamageInfo
			{ Attacker = GameObject, Weapon = GameObject, Origin = AttackOrigin, Position = PlayerCenter( player ), Damage = amount } );
	}

	void ICollisionListener.OnCollisionStart( Collision collision ) => DashTouch( collision );
	void ICollisionListener.OnCollisionUpdate( Collision collision ) => DashTouch( collision );

	void DashTouch( Collision collision )
	{
		if ( !Networking.IsHost || Health <= 0 || Action != Dash || _dashSerial != ActionSerial || ActionTime >= 1.5f ) return;
		var player = collision.Other.GameObject?.GetComponentInParent<PlayerController>();
		if ( !player.IsValid() || !IsLiveTarget( player.GameObject ) || !_dashHits.Add( player ) ) return;
		var away = (player.WorldPosition - WorldPosition).WithZ( 0 ).Normal;
		Hurt( player, 50 );
		PunchPlayer( player, away * 500 + Vector3.Up * 200, Angles.Zero );
	}
}
