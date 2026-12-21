using Sandbox.Rendering;

namespace Quake;

public abstract partial class Weapon : BaseCombatWeapon
{
	[Property] public ModelRenderer PickupRenderer { get; set; }

	[ConVar( "quake.crosshair", ConVarFlags.Saved, Help = "Draw the original Quake crosshair." )]
	private static bool ShowCrosshair { get; set; }
	[Property] public Texture Charset { get; set; }

	public override void DrawCrosshair( Painter painter, Vector2 center )
	{
		if ( !ShowCrosshair ) return;
		float scale = System.MathF.Min( painter.Bounds.Width / 320, painter.Bounds.Height / 200 );
		float half = 4 * scale;
		using var scope = painter.Scope();
		Glyphs.Draw( painter, Charset, "+", new Rect( center.x - half, center.y - half, 2 * half, 2 * half ), scale );
	}

	[ConVar( "quake.viewmodel_fov", ConVarFlags.Saved, Help = "Weapon field of view at a 4:3 aspect ratio." )]
	private static float ViewModelFov { get; set; } = 90;

	protected override void PlaceViewModel( CameraComponent camera, in CameraView view )
	{
		if ( !ViewModel.IsValid() || Owner is not { ThirdPerson: false } player )
		{
			base.PlaceViewModel( camera, view );
			return;
		}

		var speed = player.Velocity.WithZ( 0 ).Length;
		var cycle = (Time.Now % 0.6f) * (2 * System.MathF.PI / 0.6f);
		var bob = System.Math.Clamp( speed * 0.02f * (0.3f + 0.7f * System.MathF.Sin( cycle )), -7f, 4f );

		var rect = camera.ScreenRect;
		float tangent = System.MathF.Tan( (view.FieldOfView * 0.5f).DegreeToRadian() );
		if ( camera.FovAxis == CameraComponent.Axis.Horizontal && rect.Width > 0 )
			tangent *= rect.Height / rect.Width;
		float lens = 0.75f * System.MathF.Tan( (System.Math.Clamp( ViewModelFov, 1f, 179f ) * 0.5f).DegreeToRadian() );
		float stretch = tangent / lens;
		var scale = new Vector3( 1, stretch, stretch );
		var offset = view.Rotation.Inverse * Vector3.Up + Vector3.Forward * (0.4f * bob);
		ViewModel.WorldTransform = new Transform( view.Position + view.Rotation * (offset * scale), view.Rotation, scale );
	}

	protected override void OnEnabled()
	{
		base.OnEnabled();
		UpdatePickupRenderer();
	}

	protected override void OnParentChanged( GameObject oldParent, GameObject newParent )
	{
		base.OnParentChanged( oldParent, newParent );
		UpdatePickupRenderer();
	}

	private void UpdatePickupRenderer()
	{
		if ( PickupRenderer.IsValid() ) PickupRenderer.Enabled = !IsHeld;
	}

	protected override bool OnDrop()
	{
		var player = Owner;
		if ( !player.IsValid() ) return base.OnDrop();

		var eye = player.EyeTransform;
		var velocity = player.Velocity + eye.Forward * 200f + Vector3.Up * 100f;
		if ( !base.OnDrop() ) return false;

		WorldPosition = eye.Position;
		WorldRotation = Rotation.FromYaw( eye.Rotation.Yaw() );
		Tags.Remove( "nocollide_props" );
		if ( GetComponent<Rigidbody>( true ) is { } body ) body.Velocity = velocity;
		return true;
	}

	public override void DryFire()
	{
		var inventory = Inventory;
		if ( UsesAmmo && !HasPrimaryAmmo() && inventory.IsValid() && inventory.GetComponent<StockArsenal>().IsValid()
			&& StockArsenal.BestWeapon( inventory ) is { } replacement && replacement != this )
		{
			inventory.Switch( replacement );
			return;
		}
		base.DryFire();
	}

	private ShotRecoil recoil;

	protected void KickView( float degrees )
	{
		if ( degrees <= 0 || IsProxy || Owner is not { ThirdPerson: false } || Scene.Camera is not { } camera ) return;
		recoil?.Stop();
		recoil = CameraEffectSystem.Get( Scene ).Add( new ShotRecoil { Camera = camera, Duration = degrees / 10f } );
	}

	protected override void OnHolstered()
	{
		recoil?.Stop();
		recoil = null;
		base.OnHolstered();
	}

	private sealed class ShotRecoil : CameraEffectSystem.BaseEffect
	{
		public override void Evaluate( float scale, ref Vector3 position, ref Angles angles, ref float fieldOfView )
		{
			angles.pitch -= 10f * Duration * Fraction * scale;
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	protected void ReportShot( float kick = 0, SoundEvent sound = null )
	{
		OnShootEffects( new ShotEffect() );
		PlayDischarge( sound, kick );
	}

	protected void PlayDischarge( SoundEvent sound, float kick )
	{
		if ( Application.IsHeadless ) return;
		if ( sound is not null )
		{
			var handle = GameObject.PlaySound( sound );
			if ( handle.IsValid() && Owner.IsValid() && !IsProxy ) handle.SpacialBlend = 0;
		}
		KickView( kick );
	}
}
