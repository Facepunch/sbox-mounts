namespace Source1.R2;

/// <summary>
/// A gun's own effects as the game plays them. Each shot plays the script's muzzle flash at fx_muzzle_flash_attach:
/// fx_muzzle_flash_view on the viewmodel, fx_muzzle_flash_world on the world model. The shell (fx_shell_eject_*) is
/// thrown when the viewmodel's clip calls shell_eject (AE_CL_VSCRIPT_CALLBACK), as on the Kraber's rechamber, and with
/// each shot from the world model. Scoped, the viewmodel plays them from the _scoped attachments.
/// </summary>
public sealed partial class Firearm
{
	/// <summary>The shell_eject callback; the attachment is only a fallback, the script names the real one.</summary>
	internal static readonly ShellEjection ShellEvent = new ShellParticles();

	static Firearm Of( GameObject go ) => go.GetComponentInParent<Firearm>( true ) ?? go.GetComponentInParent<WeaponWorldModel>( true )?.Weapon as Firearm;

	/// <summary>
	/// Guns with a second barrel's fx (the Alternator) take turns between them, by the rounds left as the game's commented-out
	/// barrel choice did (GetShotCount() % 2), so a shot's flash and shell come from the same side.
	/// </summary>
	WeaponScriptData.Fx Barrel( WeaponScriptData.Fx first, WeaponScriptData.Fx second ) =>
		second.View is not null && Clip1 % 2 == 1 ? second : first;

	/// <summary>The script's flash; Titanfall guns never fall back to HL2's sprites, even without one.</summary>
	internal static bool MuzzleFlash( GameObject attachment, bool firstPerson )
	{
		if ( Of( attachment ) is not { Script: { } script } gun ) return true;
		var view = firstPerson ? attachment.GetComponentInParent<SourceViewModel>( true ) : null;
		var fx = gun.Barrel( script.MuzzleFlash, script.MuzzleFlash2 );
		// The second barrel's flash plays from its own attachment.
		if ( fx != script.MuzzleFlash ) attachment = gun.Port( fx.Attach, attachment, view );
		gun.Play( fx, attachment, view );
		return true;
	}

	/// <summary>A named attachment on the viewmodel (lens-placed, see <see cref="SourceViewModel.EffectAnchor"/>) or the world model.</summary>
	GameObject Port( string name, GameObject fallback, SourceViewModel view )
	{
		var renderer = view?.Renderer ?? fallback.GetComponentInParent<SkinnedModelRenderer>( true );
		if ( name is null || renderer?.Model is not { } model || !model.Attachments.All.Any( a => a.Name == name ) ) return fallback;
		var port = renderer.GetAttachmentObject( name );
		return view is null ? port : view.EffectAnchor( port );
	}

	/// <summary>Plays an fx_ system at its port, which on a viewmodel puts it on the gun as drawn and in the viewmodel's layer.</summary>
	void Play( WeaponScriptData.Fx fx, GameObject port, SourceViewModel view )
	{
		if ( view is not null && _scopedOn == view && fx.AttachScoped is { } scoped ) port = Port( scoped, port, view );
		MountedEffects.Attach( view is null ? fx.World : fx.View, port, "r2" );
	}

	sealed record ShellParticles() : ShellEjection( null, "shell" )
	{
		public override void Eject( GameObject port, Rotation eye, Vector3 inherited, string mount, SourceViewModel view = null )
		{
			if ( Of( view?.GameObject ?? port ) is not { Script: { } script } gun ) return;
			var fx = gun.Barrel( script.ShellEject, script.ShellEject2 );
			gun.Play( fx, gun.Port( fx.Attach, view?.EffectAnchor( port ) ?? port, view ), view );
		}
	}
}
