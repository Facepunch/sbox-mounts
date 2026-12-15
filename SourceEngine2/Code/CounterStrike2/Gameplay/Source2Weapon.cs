using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;
namespace SourceEngine2.CounterStrike2;

public sealed class Source2Weapon : BaseCombatWeapon, PlayerController.IEvents
{
	[Property] public List<float> ZoomLevels { get; set; } = [];
	[Property] public bool HasScope { get; set; }
	[Property] public Texture ScopeMask { get; set; }
	[Property] public Texture ScopeLens { get; set; }
	[Property] public SoundEvent ZoomSound { get; set; }
	[Property] public string NpcIdle { get; set; }
	[Property] public string NpcShoot { get; set; }
	[Property] public string NpcReload { get; set; }

	public TimeSince Shot { get; private set; } = 60;

	private int zoom;

	private float ZoomScale => zoom > 0 && IsActive && !IsReloading ? ZoomLevels[zoom - 1] / 90 : 1;

	public override bool CanSecondaryAttack() => ZoomLevels.Count > 0 && NextSecondaryFire <= 0 && !IsReloading;

	public override void SecondaryAttack()
	{
		SetNextSecondaryFire( 0.3f );
		SetZoom( (zoom + 1) % (ZoomLevels.Count + 1) );
		if ( zoom > 0 && ZoomSound is not null )
			GameObject.PlaySound( ZoomSound );
	}

	protected override void OnShootEffects( ShotEffect shot )
	{
		base.OnShootEffects( shot );
		Shot = 0;
		if ( shot.Hit || shot.HitPosition != default )
			Source2Smoke.Clear( Scene, shot.Origin ?? AimRay.Position, shot.HitPosition, 44, 1.6f );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( zoom > 0 && IsReloading )
			SetZoom( 0 );
	}

	protected override void OnHolstered()
	{
		SetZoom( 0 );
		base.OnHolstered();
	}

	private void SetZoom( int level )
	{
		zoom = level;
		if ( HasScope && WeaponModel?.Renderer is { } renderer && renderer.RenderType == ModelRenderer.ShadowRenderType.Off )
			renderer.RenderOptions.Overlay = level == 0;
	}

	void PlayerController.IEvents.OnEyeAngles( ref Angles angles )
	{
		if ( !IsProxy )
			angles *= ZoomScale;
	}

	void PlayerController.IEvents.PostCameraSetup( CameraComponent camera )
	{
		if ( IsProxy || ZoomScale >= 1 )
			return;

		camera.FieldOfView *= ZoomScale;
		if ( !HasScope )
			return;

		var side = (Screen.Width - Screen.Height) * 0.5f;
		var square = new Rect( side, 0, Screen.Height, Screen.Height );
		var center = new Vector2( Screen.Width, Screen.Height ) * 0.5f;
		if ( ScopeLens is not null )
			camera.Hud.DrawTexture( ScopeLens, square );
		if ( ScopeMask is not null )
			camera.Hud.DrawTexture( ScopeMask, square );
		camera.Hud.DrawRect( new Rect( 0, 0, side + 1, Screen.Height ), Color.Black );
		camera.Hud.DrawRect( new Rect( Screen.Width - side - 1, 0, side + 1, Screen.Height ), Color.Black );
		camera.Hud.DrawRect( new Rect( 0, center.y, Screen.Width, 1 ), Color.Black );
		camera.Hud.DrawRect( new Rect( center.x, 0, 1, Screen.Height ), Color.Black );
	}
}
