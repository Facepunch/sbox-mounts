namespace Source1.JabroniBrawl;

public sealed class Molotov : GrenadeWeapon
{
	GameObject _litWick;

	protected override string Pullback => "Charge";
	protected override string Throw => "Throw_Strong";
	protected override string SecondaryThrow => "Throw_Weak";
	protected override float FuseTime => 30;
	protected override float ThrowSpeed => 1200;
	protected override float? SecondaryThrowSpeed => 300;
	protected override float BlastRadius => 200;
	protected override float BlastDamage => 0;

	protected override float ReleaseDelay( string clip, float duration )
	{
		var release = Setup.ViewModel is { } model
			? ModelSequences.Of( model ).Get( clip )?.Events.FirstOrDefault( e => e.Id == AnimEvents.WeaponThrow )
			: null;
		return duration * (release?.Cycle ?? 2f / 3f);
	}

	protected override ThrownGrenade SpawnGrenade( Vector3 origin, Vector3 velocity, Rotation rotation )
		=> SpawnGrenade<ThrownMolotov>( origin, velocity, rotation, "models/weapons/molotov_projectile.mdl" );

	internal override void OnViewModelSequenceEvent( SourceViewModel model, SourceModelSequenceData.Event animationEvent )
	{
		if ( animationEvent.Id == AnimEvents.WeaponThrow )
		{
			_litWick?.Destroy();
			_litWick = null;
			return;
		}

		if ( animationEvent.Name != "AE_CL_CREATE_PARTICLE_EFFECT" || animationEvent.Options?.Split( ' ' ) is not
			[var particle, "follow_attachment", var attachment] ) return;
		var anchor = model.Renderer.GetAttachmentObject( attachment );
		if ( !anchor.IsValid() ) return;

		var effect = MountedEffects.Attach( particle, model.EffectAnchor( anchor ), Mount.GameId );
		if ( particle != "jb_molotov_paperlit" ) return;
		_litWick?.Destroy();
		_litWick = effect;
	}
}
