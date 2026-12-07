using GoldSrc.Maps;

namespace GoldSrc.HalfLife;

[Hide]
public partial class PlacedCharge : MapEntity, Component.IDamageable, Component.IDamageable.IEvents, Component.ICollisionListener
{
	[Property] public GameObject Thrower { get; set; }
	[Property] public bool IsMine { get; set; }
	[Property] public string EffectsMountId { get; set; }
	internal GameMount EffectsMount => EffectsMountId is null ? null : Sandbox.Mounting.Directory.Get( EffectsMountId ) as GameMount;
	bool _spent;
	float _satchelGravity = 0.5f;
	TimeUntil _nextWaterCheck;

	void Component.IDamageable.IEvents.OnDied( Component.IDamageable.DeathEvent death )
	{
		if ( !Networking.IsHost || Networking.MaxPlayers <= 1 || IsMine || !Thrower.IsValid() || death.Victim != Thrower ) return;
		if ( Thrower.GetComponentInChildren<Satchel>( true ).IsValid() ) GameObject.Destroy();
	}

	internal static void Throw( PlayerController player, Ray ray )
	{
		var go = new GameObject( false, "Satchel charge" );
		go.WorldPosition = ray.Position;
		go.WorldRotation = Rotation.LookAt( ray.Forward );
		var charge = AddSatchel( go );
		charge.Thrower = player.GameObject;
		go.Enabled = true;
		var body = go.GetComponent<Rigidbody>();
		body.Velocity = ray.Forward * 274 + player.Velocity;
		body.AngularVelocity = Vector3.Up * 400f.DegreeToRadian();
		go.NetworkSpawn( true, null );
	}

	internal static PlacedCharge AddSatchel( GameObject go )
	{
		var renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.Model = Model.Load( "mount://hl1/valve/models/w_satchel.mdl.vmdl" );
		renderer.UseAnimGraph = false;
		renderer.Sequence.Name = "onback";
		var collider = go.AddComponent<BoxCollider>();
		collider.Scale = new Vector3( 8, 8, 8 );
		collider.Friction = 0.8f;
		var body = go.AddComponent<Rigidbody>();
		body.GravityScale = 0.5f;
		body.EnableImpactDamage = false;
		body.RigidbodyFlags |= RigidbodyFlags.DisableCollisionSounds;
		return go.AddComponent<PlacedCharge>();
	}

	public override void Trigger( GameObject activator = null )
	{
		if ( Networking.IsHost && !IsMine && CanTrigger ) Detonate();
	}

	public override void TurnOff( GameObject activator = null ) => Trigger( activator );

	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || IsMine || collision.Other.IsTrigger || collision.Other.GameObject == Thrower ) return;
		var body = GetComponent<Rigidbody>();
		_satchelGravity = 1;
		if ( body.GravityScale > 0 ) body.GravityScale = 1;
		if ( collision.Contact.Speed.WithZ( 0 ).Length <= 10 ) return;
		if ( Sandbox.Mounting.Directory.Get( "hl1" ) is HalfLifeMount mount )
			mount.NpcAudio.Emit( "weapons/g_bounce", collision.Contact.Point );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( IsMine ) { CheckMine(); return; }
		if ( _nextWaterCheck > 0 ) return;
		_nextWaterCheck = 0.1f;
		var body = GetComponent<Rigidbody>();
		if ( WaterBody.Find( Scene, WorldPosition + Vector3.Up * 4 ).IsValid() )
		{
			body.GravityScale = 0;
			body.Velocity = body.Velocity * 0.8f + Vector3.Up * 8;
			body.AngularVelocity *= 0.9f;
		}
		else
		{
			body.GravityScale = _satchelGravity;
			if ( WaterBody.Find( Scene, WorldPosition - Vector3.Up * 4 ).IsValid() )
				body.Velocity += Vector3.Down * 8;
		}
	}

	void Component.IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || !IsMine || _spent || _detonateAt.HasValue || damage.Damage <= 0 ) return;

		if ( _arm > 0 && damage.Damage < _mineHealth )
		{
			_disarmed = true;
			_detonateAt = 0.1f;
			StopChargeSound();
			return;
		}
		_mineHealth -= damage.Damage;
		if ( _mineHealth > 0 ) return;
		if ( damage.Attacker?.GetComponentInParent<PlayerController>() is { } attacker ) Thrower = attacker.GameObject;
		TriggerMine();
	}

	void TriggerMine()
	{
		if ( _detonateAt.HasValue ) return;
		StopChargeSound();
		OnMineTriggered();
		_detonateAt = Game.Random.Float( 0.1f, 0.3f );
	}

	internal void Detonate()
	{
		if ( _spent ) return;
		_spent = true;
		var normal = IsMine ? WorldRotation.Forward : Vector3.Up;
		var contact = Scene.Trace.Ray( WorldPosition + normal * 8, WorldPosition - normal * (IsMine ? 64 : 40) )
			.IgnoreGameObjectHierarchy( GameObject ).Run();
		const float normalDamage = 150;
		var damage = !IsMine && Networking.MaxPlayers > 1 ? 120 : normalDamage;
		Blast.Detonate( GameObject, Thrower.IsValid() ? Thrower : GameObject, contact.Hit ? contact.EndPosition : WorldPosition, contact.Hit ? contact.Normal : normal, damage, contact.Hit, EffectsMount, normalDamage: normalDamage );
		GameObject.Destroy();
	}
}
