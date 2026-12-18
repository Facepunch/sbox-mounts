namespace Source1.Bgt;

public sealed class Tazer : Weapon
{
	[Sync, Change( nameof( OnTargetChanged ) )] GameObject Target { get; set; }

	GameObject _muzzle, _victim, _flash, _arc;
	TimeUntil _nextCharge;
	System.IDisposable _movement;

	void OnTargetChanged( GameObject previous, GameObject current )
	{
		if ( previous.IsValid() ) previous.GetComponent<Character>()?.SetTazered( this, false );
		_movement?.Dispose();
		_movement = null;
		if ( !current.IsValid() ) return;
		current.GetComponent<Character>()?.SetTazered( this, true );
		if ( !Application.IsDedicatedServer ) AttachToChest( current, "electrical_test" );
		if ( current.GetComponent<PlayerController>() is { IsProxy: false } player && !Application.IsDedicatedServer )
			_movement = Scene.AddHook( GameObjectSystem.Stage.StartFixedUpdate, 0, () =>
			{
				if ( !player.IsValid() || player.IsProxy || !player.UseInputControls ) return;
				Input.AnalogMove = Vector3.Zero;
				Input.Clear( "jump" );
			}, nameof( Tazer ), "Electrocuted player movement" );
	}

	public override void DrawCrosshair( Painter painter, Vector2 center ) => Mount.DrawCrosshair( this, painter, center );

	public override void PrimaryAttack()
	{
		if ( Target.IsValid() ) return;
		var hit = TraceTarget();
		var target = Character( hit.GameObject );
		if ( target.IsValid() )
		{
			if ( IsHeld && !TakePrimaryAmmo() ) return;
			Target = target;
			Shock( hit );
		}
		Discharge( target.IsValid() );
	}

	SceneTraceResult TraceTarget() => Scene.Trace.Ray( AimRay, Ballistics.Range )
		.IgnoreGameObjectHierarchy( AimIgnoreRoot ).UseHitboxes().Run();

	static GameObject Character( GameObject obj ) => obj.IsValid()
		? obj.GetComponentInParent<PlayerController>()?.GameObject ?? obj.GetComponentInParent<Sandbox.Npcs.BaseNpc>()?.GameObject
		: null;

	void Shock( SceneTraceResult hit )
	{
		hit.Direction = AimRay.Forward;
		ShootBullet( hit, Ballistics.Damage, 0, ["shock"], hitboxTags: false );
		_nextCharge = 1;
	}

	protected override void Think()
	{
		base.Think();
		if ( !Target.IsValid() ) return;
		if ( !HasOwner || !Input.Down( "attack1" ) ) { Target = null; return; }
		var hit = TraceTarget();
		if ( Character( hit.GameObject ) != Target ) { Target = null; return; }
		if ( _nextCharge > 0 ) return;
		if ( !TakePrimaryAmmo() ) { Target = null; return; }
		Shock( hit );
	}

	GameObject Muzzle()
	{
		var model = WeaponModel;
		if ( !model.IsValid() || !model.Renderer.IsValid() ) return null;
		var view = model as SourceViewModel;
		var muzzle = model.Renderer.GetAttachmentObject( view.IsValid() ? view.MuzzleAttachment : "muzzle" );
		return view.IsValid() && muzzle.IsValid() ? view.EffectAnchor( muzzle ) : muzzle;
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void Discharge( bool hit )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( WeaponModel is SourceViewModel view ) view.PlaySequence( view.Fire );
		if ( !hit ) MountedEffects.Attach( "tazer_muzzle_fail", Muzzle(), "bgt" );
		if ( Sounds.Sound( hit ? "Weapon_Tazer.Primary" : "Weapon_Tazer.NoTarget", "bgt" ) is { } sound )
			Sounds.PlayWeaponSound( this, sound );
		PostWeaponEvent( WeaponEvents.Attack );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Application.IsDedicatedServer ) return;
		var muzzle = Target.IsValid() ? Muzzle() : null;
		if ( _muzzle == muzzle && _victim == Target ) return;
		StopEffects();
		if ( !muzzle.IsValid() || !Target.IsValid() ) return;
		_muzzle = muzzle;
		_victim = Target;
		_flash = MountedEffects.Attach( "tazer_muzzle_fire", muzzle, "bgt" );
		_arc = AttachToChest( Target, "electrictazer_fire" );
		if ( _arc?.GetComponent<SourceParticlePathConstraint>() is { } path )
		{
			path.Start = muzzle;
			path.End = _arc;
		}
	}

	static GameObject AttachToChest( GameObject target, string particle )
	{
		var chest = target.GetComponentInChildren<SkinnedModelRenderer>()?.GetAttachmentObject( "upperchest" );
		return chest.IsValid() ? MountedEffects.Attach( particle, chest, "bgt" )
			: MountedEffects.Attach( particle, target, "bgt", new Transform( target.WorldTransform.PointToLocal( target.GetBounds().Center ) ) );
	}

	void StopEffects()
	{
		if ( _flash.IsValid() ) ITemporaryEffect.DisableLoopingEffects( _flash );
		if ( _arc.IsValid() ) ITemporaryEffect.DisableLoopingEffects( _arc );
		_muzzle = _victim = _flash = _arc = null;
	}

	protected override void OnDisabled()
	{
		if ( !IsProxy ) Target = null;
		else OnTargetChanged( Target, null );
		StopEffects();
		base.OnDisabled();
	}
}
