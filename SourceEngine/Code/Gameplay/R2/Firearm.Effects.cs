using System;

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

	bool SecondBarrel => Clip1 % 2 == 1;

	/// <summary>
	/// Guns with a second barrel's fx (the Alternator) take turns between them, by the rounds left as the game's commented-out
	/// barrel choice did (GetShotCount() % 2), so a shot's flash and shell come from the same side.
	/// </summary>
	WeaponScriptData.Fx Barrel( WeaponScriptData.Fx first, WeaponScriptData.Fx second ) =>
		second.View is not null && SecondBarrel ? second : first;

	/// <summary>The script's flash; Titanfall guns never fall back to HL2's sprites, even without one.</summary>
	internal static bool MuzzleFlash( GameObject attachment, bool firstPerson )
	{
		if ( Of( attachment ) is not { Script: { } script } gun ) return true;
		var view = firstPerson ? attachment.GetComponentInParent<ViewModel>( true ) : null;
		var fx = gun.Barrel( script.MuzzleFlash, script.MuzzleFlash2 );
		// The second barrel's flash plays from its own attachment.
		if ( fx != script.MuzzleFlash ) attachment = gun.Port( fx.Attach, attachment, view );
		gun.Play( fx, attachment, view );
		return true;
	}

	/// <summary>A named attachment on the viewmodel (lens-placed, see <see cref="ViewModel.EffectAnchor"/>) or the world model.</summary>
	GameObject Port( string name, GameObject fallback, ViewModel view )
	{
		var renderer = view?.Renderer ?? fallback.GetComponentInParent<SkinnedModelRenderer>( true );
		if ( name is null || renderer?.Model is not { } model || !model.Attachments.All.Any( a => a.Name == name ) ) return fallback;
		var port = renderer.GetAttachmentObject( name );
		return view is null ? port : view.EffectAnchor( port );
	}

	/// <summary>Plays an fx_ system at its port, which on a viewmodel puts it on the gun as drawn and in the viewmodel's layer.</summary>
	void Play( WeaponScriptData.Fx fx, GameObject port, ViewModel view )
	{
		if ( view is not null && _scopedOn == view && fx.AttachScoped is { } scoped ) port = Port( scoped, port, view );
		MountedEffects.Attach( view is null ? fx.World : fx.View, port, "r2" );
	}

	protected override void DrawTracer( Vector3 start, Vector3 end )
	{
		if ( Script is not { } script ) return;
		var isFirstPerson = LocalPlayer && WeaponModel is ViewModel;
		var tracer = isFirstPerson && !string.IsNullOrWhiteSpace( script.TracerEffectView )
			? script.TracerEffectView : script.TracerEffect;
		if ( !string.IsNullOrWhiteSpace( tracer ) )
		{
			var delta = end - start;
			var rotation = delta.LengthSquared > 0.01f ? Rotation.LookAt( delta ) : Rotation.Identity;
			MountedEffects.Spawn( tracer, new Transform( start, rotation ), "r2", end );
		}
		if ( string.Equals( script.ClassName, "mp_weapon_defender", StringComparison.OrdinalIgnoreCase )
			|| tracer?.Contains( "defender_beam", StringComparison.OrdinalIgnoreCase ) == true )
		{
			ChargeBeamEffect.Spawn( Scene, start, end );
		}
	}

	sealed record ShellParticles() : ShellEjection( null, "shell" )
	{
		public override void Eject( GameObject port, Rotation eye, Vector3 inherited, string mount, ViewModel view = null )
		{
			if ( Of( view?.GameObject ?? port ) is not { Script: { } script } gun ) return;
			var fx = gun.Barrel( script.ShellEject, script.ShellEject2 );
			gun.Play( fx, gun.Port( fx.Attach, view?.EffectAnchor( port ) ?? port, view ), view );
		}
	}
}

/// <summary>Fading additive Charge Rifle laser beam from the visible muzzle to the hit point.</summary>
[Hide]
sealed class ChargeBeamEffect : Component
{
	const float Duration = 0.28f;
	static readonly Color OuterColor = new( 1.0f, 0.35f, 0.08f, 1.0f );
	static readonly Color CoreColor = new( 1.0f, 0.92f, 0.65f, 1.0f );

	LineRenderer _outer;
	LineRenderer _core;
	TimeSince _age;

	internal static void Spawn( Scene scene, Vector3 start, Vector3 end )
	{
		if ( Application.IsDedicatedServer || !scene.IsValid() || !start.IsFinite || !end.IsFinite ) return;
		var go = new GameObject( scene, false, "Charge Rifle Beam" ) { NetworkMode = NetworkMode.Never };
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.WorldPosition = start;
		var fx = go.AddComponent<ChargeBeamEffect>();
		fx._outer = AddBeamLine( go, start, end, 9f, OuterColor );
		var coreObj = new GameObject( go, true, "Core" ) { NetworkMode = NetworkMode.Never };
		coreObj.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		fx._core = AddBeamLine( coreObj, start, end, 3f, CoreColor );
		fx._age = 0;
		go.Enabled = true;
	}

	static LineRenderer AddBeamLine( GameObject host, Vector3 start, Vector3 end, float width, Color color )
	{
		var line = host.AddComponent<LineRenderer>();
		line.UseVectorPoints = true;
		line.VectorPoints = [start, end];
		line.Width = width;
		line.Color = color;
		line.Opaque = false;
		line.Additive = true;
		line.CastShadows = false;
		line.Lighting = false;
		return line;
	}

	protected override void OnUpdate()
	{
		var t = _age / Duration;
		if ( t >= 1f )
		{
			GameObject.Destroy();
			return;
		}
		var fade = 1f - t;
		var intensity = fade * fade;
		if ( _outer.IsValid() )
		{
			_outer.Width = MathX.Lerp( 9f, 1.5f, t );
			_outer.Color = OuterColor.WithAlpha( intensity );
		}
		if ( _core.IsValid() )
		{
			_core.Width = MathX.Lerp( 3f, 0.4f, t );
			_core.Color = CoreColor.WithAlpha( intensity );
		}
	}
}
