namespace Source1.JabroniBrawl;

public sealed class FrictionGrenade : GrenadeWeapon
{
	protected override string Pullback => "drawbackhigh";
	protected override string Throw => "throw";
	protected override string SecondaryThrow => "roll";
	protected override float FuseTime => 30;
	protected override float ThrowSpeed => 1200;
	protected override float BlastRadius => 160;
	protected override float BlastDamage => 0;
	protected override bool CanRoll => true;
	protected override float? SecondaryFuseTime => 0;
	protected override float SpinScale => 1;
	SourceViewModel _effectView;

	protected override ThrownGrenade SpawnGrenade( Vector3 origin, Vector3 velocity, Rotation rotation )
		=> SpawnGrenade<ThrownFrictionGrenade>( origin, velocity, rotation, "models/weapons/w_friction.mdl" );

	protected override void OnViewModelPlaced( SourceViewModel model )
	{
		if ( _effectView == model || !model.Renderer.IsValid() ) return;
		_effectView = model;
		MountedEffects.Attach( "jb_vm_frictionnade", model.GameObject, Mount.GameId );
	}
}
