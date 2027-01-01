namespace Source1.Hl2;

public sealed class Scanner : CreatureNpc
{
	[Property] public bool CanDeathDive { get; set; }
	SoundHandle _motor;
	Vector3 _diveDirection, _velocity;
	float _roll, _diveDamage;
	bool _diving;

	protected override async void OnStart()
	{
		base.OnStart();
		var skill = await SkillData.Read( MountContent.Of( GameObject ) );
		_diveDamage = skill.Get( "sk_scanner_dmg_dive", 0 );
	}

	protected override bool BeginDeathSequence( Component.IDamageable.DeathEvent death )
	{
		if ( !CanDeathDive || !AttackTarget.IsValid() || death.DamageInfo.Tags.Has( "dissolve" ) ) return false;
		var offset = AttackTarget.WorldPosition - WorldPosition;
		if ( offset.z >= -120 || offset.Length <= 360 ) return false;

		_diveDirection = offset.Normal;
		_velocity = GetVelocity( GameObject );
		_roll = Game.Random.Float( 20, 420 ) * (Game.Random.Int( 0, 1 ) == 0 ? -1 : 1);
		_diving = true;
		Movement?.Stop();
		SmokeTrail.DamageSmoke( GameObject, Vector3.Zero, MountContent.Of( GameObject ) );
		PlayDiveSound( WorldPosition, MountContent.Of( GameObject ), Voice );
		return true;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void PlayDiveSound( Vector3 position, string mount, string voice )
	{
		if ( !Application.IsHeadless && Sounds.Sound( $"{voice}.DiveBomb", mount ) is { } sound )
			Sound.Play( sound, position );
	}

	void Dive()
	{
		_velocity = _velocity * System.MathF.Pow( 0.05f, Time.Delta ) + _diveDirection * (1600 * Time.Delta);
		var dest = WorldPosition + _velocity * Time.Delta;
		var box = GetComponentInChildren<BoxCollider>();
		var hit = Scene.Trace.Box( BBox.FromPositionAndSize( box.Center, box.Scale ), WorldPosition, dest )
			.WithCollisionRules( Tags ).WithoutTags( "trigger" ).IgnoreGameObjectHierarchy( GameObject ).Run();
		WorldPosition = hit.EndPosition;
		WorldRotation *= Rotation.FromRoll( _roll * Time.Delta );
		if ( !hit.Hit ) return;

		if ( hit.GameObject.IsValid() && (hit.GameObject.GetComponentInParent<Scanner>().IsValid()
			|| hit.GameObject.GetComponentInParent<Pickup>() is { Kind: Pickup.Kinds.Armour }) )
		{
			_velocity += hit.Normal * ((1 - hit.Fraction) * _velocity.Length);
			return;
		}

		var impulse = _velocity.Normal * DamageForce.FromDamage( _diveDamage );
		if ( hit.GameObject?.GetComponentInParent<Prop>() is { } prop )
			PropDamage.ApplyHit( prop.GameObject, GameObject, GameObject, hit.EndPosition, hit.HitPosition, impulse, _diveDamage, [DamageTags.Melee] );
		else if ( hit.GameObject.IsValid() )
			Damage( hit.GameObject, WorldPosition, hit.HitPosition, DamageTags.Melee, _diveDamage, impulse: impulse );
		_diving = false;
		FinishDeath();
	}

	protected override GameObject CreateRagdoll()
	{
		var mount = MountContent.Of( GameObject );
		string[] pieces = CanDeathDive ? ["scanner_gib01", "scanner_gib02", "scanner_gib04", "scanner_gib05"] :
			["shield_scanner_gib1", "shield_scanner_gib2", "shield_scanner_gib3", "shield_scanner_gib4", "shield_scanner_gib5", "shield_scanner_gib6"];
		foreach ( var piece in pieces )
		{
			var model = Model.Load( $"mount://{mount}/models/gibs/{piece}.mdl.vmdl" );
			if ( model is null || model.IsError ) continue;
			var gib = new GameObject( false, piece );
			gib.Tags.Add( "debris", "removable" );
			gib.WorldTransform = WorldTransform;
			var prop = gib.AddComponent<Prop>();
			prop.Model = model;
			gib.Enabled = true;
			gib.NetworkSpawn( true, null );
			if ( gib.GetComponent<Rigidbody>() is { } body )
				body.Velocity = Vector3.Random.Normal * Game.Random.Float( 250, 500 );
			prop.Invoke( 30, prop.DestroyGameObject );
		}
		new Explosion { Source = GameObject, Position = WorldPosition, Rotation = WorldRotation, Damage = 64, Radius = 64 }.Spawn( applyDamage: false );
		return null;
	}

	protected override void OnEnabled()
	{
		base.OnEnabled();
		if ( !Application.IsDedicatedServer )
			_motor = GameObject.PlaySound( Sounds.Sound( $"{Voice}.FlyLoop", MountContent.Of( GameObject ) ) );
	}

	protected override void OnUpdate()
	{
		if ( _diving )
		{
			Dive();
			return;
		}
		base.OnUpdate();
		if ( !_motor.IsValid() ) return;
		var speed = Animation.MoveVelocity.Length / MoveSpeed;
		_motor.Volume = MathX.Lerp( _motor.Volume, 0.25f + 0.75f * speed, Time.Delta * 10 );
		_motor.Pitch = MathX.Lerp( _motor.Pitch, System.Math.Min( 2.55f, 0.8f + 0.2f * speed ), Time.Delta * 10 );
	}

	protected override void OnDisabled()
	{
		_motor?.Stop();
		base.OnDisabled();
	}
}
