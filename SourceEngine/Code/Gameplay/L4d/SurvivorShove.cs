using Sandbox.Npcs;

namespace Source1.L4d;

[Hide]
public class SurvivorShove : Component
{
	const float Interval = 0.7f;
	const float Window = 0.2f;
	const float Range = 75;
	readonly HashSet<GameObject> _struck = [];
	TimeUntil _ready;
	TimeUntil? _swing;
	SkinnedModelRenderer _swingBody;
	Weapon _weapon;

	internal static void Configure( Weapon weapon ) => Configure<SurvivorShove>( weapon );

	internal static void Configure<T>( Weapon weapon ) where T : SurvivorShove, new()
	{
		weapon.GameObject.AddComponent<T>();
		weapon.SecondaryDelay = Interval;
		weapon.SecondaryAutomatic = true;
	}

	internal void Swing()
	{
		_weapon ??= GetComponent<Weapon>();
		if ( !Networking.IsHost && !TryShove( _weapon, Interval ) ) return;
		_weapon.DelayPrimaryFire( Interval );
		if ( !Networking.IsHost ) PlaySwing( _weapon );
		BeginSwing();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void BeginSwing() => StartOnHost( Rpc.Caller == Connection.Local ? null : Rpc.Caller );

	internal void StartOnHost( Connection predictedBy = null )
	{
		_weapon ??= GetComponent<Weapon>();
		if ( !_weapon.IsActive || _weapon.IsDeploying || _ready > 0 ) return;
		if ( !TryShove( _weapon, Interval ) ) return;
		_ready = Interval;
		_swing = Window;
		_struck.Clear();
		SwingEffects( predictedBy );
		CheckContact();
	}

	protected virtual bool TryShove( Weapon weapon, float interval ) => true;

	protected override void OnFixedUpdate()
	{
		if ( _swing is not { } end ) return;
		if ( end <= 0 || !_weapon.IsActive ) EndSwing();
		else if ( Networking.IsHost ) CheckContact();
	}

	void CheckContact()
	{
		var aim = _weapon.Owner.IsValid() ? _weapon.Owner.EyeTransform.ForwardRay : _weapon.AimRay;
		var hit = MeleeWeapon.TraceSwing( _weapon, aim, Range );
		if ( !hit.Hit || !hit.GameObject.IsValid() ) return;
		var actor = hit.GameObject.GetComponentInParent<BaseNpc>();
		var player = hit.GameObject.GetComponentInParent<PlayerController>();
		var target = actor?.GameObject ?? player?.GameObject ?? hit.GameObject;
		if ( !_struck.Add( target ) ) return;
		if ( player.IsValid() )
		{
			SmokerTongued.Shoved( player.GameObject );
			InfectedGrab.Shoved( player.GameObject );
		}
		if ( player.IsValid() || actor.IsValid() && actor.GetDisposition( _weapon.AimIgnoreRoot ) == Disposition.Friendly ) return;

		var hitActor = actor.IsValid();
		var push = aim.Forward.WithZ( System.MathF.Max( aim.Forward.z, 0.1f ) ).Normal;
		if ( hitActor && actor is not (Charger or Tank) ) Npcs.Knockback( target, push * 300 );
		var body = hit.GameObject.GetComponentInParent<Rigidbody>();
		var force = 0f;
		if ( !hitActor && body is { MotionEnabled: true } && body.Mass <= 400 )
		{
			// The club hit acts at contact. The extra shove adds linear velocity at the center of mass.
			force = DamageForce.FromDamage( 10 );
			using var recipient = Rpc.FilterInclude( body.Network.Owner ?? Connection.Local );
			PropDamage.ApplyImpulseAt( body.GameObject, body.WorldTransform.PointToWorld( body.MassCenter ), push * (body.Mass * 25) );
		}
		var prop = hit.GameObject.GetComponentInParent<Prop>();
		var damage = 10 * (prop?.Model?.GetData<PropDamageModifiers>()?.Club ?? 1);
		hit.Direction = aim.Forward;
		BaseCombatWeapon.ShootBullet( hit, damage, force, _weapon.AttackInstigator, GameObject, [DamageTags.Melee, "club"], false );
		HitEffects( hit.EndPosition, hitActor );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void SwingEffects( Connection predictedBy )
	{
		var weapon = _weapon ??= GetComponent<Weapon>();
		_swing = Window;
		_swingBody = weapon.Holder?.Renderer;
		weapon.PlayBodyAttack( HumanHoldGraph.AlternateAttackVariant );
		// The owner already started an unconditional shove. Give/heal attempts are decided by the host.
		if ( predictedBy is not null && predictedBy == Connection.Local ) return;
		weapon.DelayPrimaryFire( Interval );
		if ( !Application.IsDedicatedServer ) PlaySwing( weapon );
	}

	void PlaySwing( Weapon weapon )
	{
		if ( weapon.WeaponModel is WeaponViewModel view && view.Renderer?.Model is { } model )
			view.PlayShove( ModelSequences.Of( model ) );
		if ( Sounds.Sound( "Weapon.Swing", MountContent.OfWeapon( weapon ) ) is { } sound ) GameObject.PlaySound( sound );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void HitEffects( Vector3 position, bool actor )
	{
		if ( !Application.IsDedicatedServer && Sounds.Sound( actor ? "Weapon.HitInfected" : "Weapon.HitWorld", MountContent.OfWeapon( GetComponent<Weapon>() ) ) is { } sound )
			Sound.Play( sound, position );
	}

	void EndSwing()
	{
		_swing = null;
		if ( _swingBody.IsValid() ) _swingBody.Animation.Parameters.TrySet( "holdtype_attack", 0f );
		_swingBody = null;
	}

	protected override void OnDisabled() => EndSwing();
}
