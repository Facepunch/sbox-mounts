namespace Source1.JabroniBrawl;

public sealed class RearGasGrenade : GrenadeWeapon
{
	GameObject _canisterGas;

	protected override string Pullback => "pullback";
	protected override string Throw => "throw";
	protected override float FuseTime => 3;
	protected override float ThrowSpeed => 1200;
	protected override float BlastRadius => 275;
	protected override float BlastDamage => 20;
	protected override bool CooksFuse => true;
	protected override float? SecondaryFuseTime => FuseTime;
	protected override float SpinScale => 1;

	protected override ThrownGrenade SpawnGrenade( Vector3 origin, Vector3 velocity, Rotation rotation )
	{
		var grenade = SpawnGrenade<ThrownRearGasGrenade>( origin, velocity, rotation, "models/weapons/rear_gas_projectile.mdl" );
		if ( grenade.IsValid() ) grenade.ContactDetonation = SecondaryPrimed;
		return grenade;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( _canisterGas.IsValid() || WeaponModel is not SourceViewModel view || !view.Renderer.IsValid() ) return;
		var attachment = view.Renderer.GetAttachmentObject( "particle" );
		if ( attachment.IsValid() )
			_canisterGas = MountedEffects.Attach( "vm_rear_gas_inside", view.EffectAnchor( attachment ), Mount.GameId );
	}
}
