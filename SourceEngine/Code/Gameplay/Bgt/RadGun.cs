namespace Source1.Bgt;

public sealed class RadGun : Weapon
{
	[Sync] bool Firing { get; set; }
	[Sync] bool Contact { get; set; }
	[Sync( SyncFlags.Interpolate )] Vector3 EndPoint { get; set; }

	TimeUntil _nextRound, _nextTick;
	GameObject _lastTarget;
	float _dose;

	public override Ray AimRay => HasOwner ? Owner.EyeTransform.ForwardRay : base.AimRay;
	public override void DrawCrosshair( Painter painter, Vector2 center ) => Mount.DrawCrosshair( this, painter, center );

	public override void PrimaryAttack()
	{
		if ( Firing || !TakePrimaryAmmo() ) return;
		Firing = true;
		_nextRound = 1;
		_nextTick = 0;
		Track();
		StartBeam();
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void StartBeam()
	{
		WeaponModel?.OnAttack();
		PostWeaponEvent( WeaponEvents.Attack );
	}

	protected override void Think()
	{
		base.Think();
		if ( !Firing ) return;
		if ( !HasOwner || !Input.Down( "attack1" ) || (_nextRound <= 0 && !TakePrimaryAmmo()) )
		{
			Firing = Contact = false;
			_lastTarget = null;
			SetNextFire( PrimaryDelay );
			return;
		}
		if ( _nextRound <= 0 ) _nextRound = 1;
		Track();
	}

	void Track()
	{
		var aim = AimRay;
		var hit = Scene.Trace.Ray( aim, Ballistics.Range ).IgnoreGameObjectHierarchy( AimIgnoreRoot ).WithoutTags( "trigger" ).UseHitboxes().Run();
		EndPoint = hit.EndPosition;
		var target = hit.GameObject.IsValid() ? hit.GameObject.GetComponentInParent<PlayerController>()?.GameObject
			?? hit.GameObject.GetComponentInParent<Sandbox.Npcs.BaseNpc>()?.GameObject : null;
		Contact = target.IsValid();
		if ( _nextTick > 0 ) return;
		_nextTick = 0.2f;
		if ( !Contact )
		{
			_dose = System.Math.Max( Ballistics.Damage, _dose - 2 );
			return;
		}
		if ( target != _lastTarget ) _dose = Ballistics.Damage;
		_lastTarget = target;
		hit.Direction = aim.Forward;
		ShootBullet( hit, _dose, 0, ["radiation"], hitboxTags: false );
		_dose += 0.25f;
	}

	GameObject _anchor, _beam, _muzzle, _stream, _tip, _impact;
	SoundHandle _hum, _hitSound;
	bool _wasFiring, _hadContact;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Application.IsDedicatedServer ) return;
		if ( !Firing || !IsActive )
		{
			StopEffects();
			return;
		}

		var model = WeaponModel;
		if ( !model.IsValid() || !model.Renderer.IsValid() ) return;
		var view = model as SourceViewModel;
		var muzzle = model.Renderer.GetAttachmentObject( view.IsValid() ? view.MuzzleAttachment : "muzzle" );
		if ( !muzzle.IsValid() ) return;
		if ( view.IsValid() ) muzzle = view.EffectAnchor( muzzle );
		if ( muzzle != _anchor )
		{
			ClearBeam();
			_anchor = muzzle;
			_muzzle = MountedEffects.Attach( "raygun_muzzle", muzzle, "bgt" );
			_tip = new GameObject( "Rad Gun target" ) { NetworkMode = NetworkMode.Never, WorldPosition = EndPoint };
			_stream = MountedEffects.Attach( "radiation_fire", muzzle, "bgt" );
			if ( _stream?.GetComponent<SourceParticlePathConstraint>() is { } path )
			{
				path.Start = muzzle;
				path.End = _tip;
			}
			_beam = new GameObject( "Rad Gun beam" ) { NetworkMode = NetworkMode.Never };
			_beam.AddComponent<ModelRenderer>().Model = Model.Load( "mount://bgt/models/vfx/raygun/raygun_beam.mdl.vmdl" );
		}
		_tip.WorldPosition = EndPoint;
		var span = EndPoint - muzzle.WorldPosition;
		// The beam mesh extends twelve inches along its local Y axis.
		if ( span.Length > 0.01f )
			_beam.WorldTransform = new Transform( muzzle.WorldPosition, Rotation.LookAt( span ) * Rotation.FromYaw( -90 ), new Vector3( 1, span.Length / 12, 1 ) );
		if ( !_wasFiring && Sounds.WeaponSound( this, "single_shot" ) is { } hum ) _hum = Sounds.PlayWeaponSound( this, hum );
		_wasFiring = true;
		if ( _hitSound.IsValid() ) _hitSound.Position = EndPoint;
		if ( Contact && !_impact.IsValid() ) _impact = MountedEffects.Attach( "raygun_impact", _tip, "bgt" );
		if ( Contact == _hadContact ) return;
		if ( Contact && Sounds.WeaponSound( this, "special2" ) is { } hitSound ) _hitSound = Sound.Play( hitSound, EndPoint );
		if ( !Contact )
		{
			_hitSound?.Stop();
			_impact?.Destroy();
		}
		_hadContact = Contact;
	}

	void ClearBeam()
	{
		_beam?.Destroy();
		_muzzle?.Destroy();
		_stream?.Destroy();
		_tip?.Destroy();
		_anchor = null;
	}

	void StopEffects()
	{
		if ( !_wasFiring ) return;
		ClearBeam();
		_hum?.Stop();
		_hitSound?.Stop();
		Sounds.PlayWeaponSound( this, "special1" );
		_hadContact = _wasFiring = false;
	}

	protected override void OnDisabled()
	{
		if ( !IsProxy ) Firing = Contact = false;
		_lastTarget = null;
		StopEffects();
		base.OnDisabled();
	}
}
