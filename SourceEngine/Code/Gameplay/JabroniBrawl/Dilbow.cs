namespace Source1.JabroniBrawl;

public sealed class Dilbow : InstagibWeapon
{
	const float ReloadDelay = 0.5f;
	TimeUntil _reloadAt;
	bool _reloadPending;

	public Dilbow()
	{
		Ballistics = Ballistics with { Damage = 5000 };
		RagdollImpactScale = 0;
	}

	protected override void DrawTracer( Vector3 start, Vector3 end ) => ShockBeam.Create( start, end );

	protected override void OnShootEffects( ShotEffect shot )
	{
		base.OnShootEffects( shot );
		if ( Application.IsDedicatedServer || shot.NoEvents ) return;

		_reloadAt = ReloadDelay;
		_reloadPending = true;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Application.IsDedicatedServer ) return;

		var suffix = Mount.UseSfwModels ? "_sfw.mdl" : ".mdl";
		Mount.UpdateWeaponModel( ViewModel, "models/weapons/v_dilbow" + suffix );
		Mount.UpdateWeaponModel( WorldModel, "models/weapons/w_dilbow" + suffix );
		Mount.UpdateWeaponModel( DroppedGameObject, "models/weapons/w_dilbow" + suffix );

		if ( !_reloadPending || _reloadAt > 0 ) return;
		_reloadPending = false;
		if ( !IsActive ) return;

		Sounds.PlayWeaponSound( this, "reload" );
		(WeaponModel as SourceViewModel)?.OnThrow( "reload" );
	}

	protected override void OnHolstered()
	{
		_reloadPending = false;
		base.OnHolstered();
	}
}
