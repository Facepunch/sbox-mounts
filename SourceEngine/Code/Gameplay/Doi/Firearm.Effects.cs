namespace Source1.Doi;

public partial class Firearm
{
	const string LastShotActivity = "ACT_VM_SHOOTLAST";
	const string ClipModel = "models/weapons/shells/garand_clip.mdl";

	Model ViewModelMesh => (WeaponModel as ViewModel)?.Renderer?.Model ?? Setup.ViewModel;

	string ViewSequence( string activity ) => ViewModelMesh is { IsValid: true } model ? ModelSequences.Of( model ).FindActivity( activity ) : null;

	internal override IEnumerable<(string Name, bool Loop)> AdditionalViewSequences =>
		new[] { ViewSequence( LastShotActivity ), ViewSequence( SelectorActivity ) }.Where( x => x is not null ).Select( x => (x, false) )
			.Concat( AimSequences );

	/// <summary>The shot that empties a weapon has its own animation where the action stays open, or a Garand throws its clip.</summary>
	internal override string SelectAttackClip( WeaponClips clips ) => AimedShot() ?? (UsesPrimaryClip && Clip1 == 0 ? ViewSequence( LastShotActivity ) : null);

	/// <summary>Casings, and the Garand's empty clip, leave the weapon when its animation says so: with the shot, the bolt or the reload.</summary>
	void EjectFromEvent( ViewModel model, SourceModelSequenceData.Event animationEvent )
	{
		// The Garand's ping, which its animations play as a sound of their own kind.
		if ( animationEvent.Name == "AE_VM_GLOBALSOUND" && Sounds.Sound( animationEvent.Options, MountContent.Of( model.Renderer.Model ) ) is { } ring )
			Sounds.PlayWeaponSound( this, ring );

		var casing = animationEvent.Name switch
		{
			"AE_CL_CREATE_PARTICLE_BRASS" => (Setup.Data as WeaponData)?.ShellModel,
			"AE_EMIT_SHELL_CLIP" => ClipModel,
			_ => null
		};
		if ( casing is null || !model.ShellEjectGameObject.IsValid() || !Scene.Camera.IsValid() ) return;
		// The game's data gives casings no lifetime. Here they lie a few seconds, where Source's own last a second or two.
		new ShellEjection( casing, null, Game.Random.Float( 6, 9 ) ).Eject( model.ShellEjectGameObject, Scene.Camera.WorldRotation,
			Owner.IsValid() ? Owner.Velocity : Vector3.Zero, MountContent.Of( model.Renderer.Model ), model );
	}
}
