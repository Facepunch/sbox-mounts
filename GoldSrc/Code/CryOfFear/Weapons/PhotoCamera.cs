using System.Runtime.CompilerServices;
using GoldSrc.HalfLife;
using GoldSrc.Maps;
using Sandbox.Rendering;

namespace GoldSrc.CryOfFear;

[Title( "Camera" ), Category( "Cry of Fear" )]
[WeaponPickup( "camera", null, 0, WeaponBucket.Equipment, 5, SelectionBucket = 6, Weight = 1, ModelDirectory = "models/weapons/camera", Mount = "cof" )]
public sealed class PhotoCamera : StudioWeapon
{
	const float ExposureTime = 39f / 30;
	const float FocusDistance = 512;
	const float WideFlashDistance = 1024;
	const float FocusedFlashRadius = 64;
	const float FlashLifetime = 0.1f;
	const int PhotoSize = 256;
	static readonly ConditionalWeakTable<PlayerController, object> DrawnPlayers = new();
	static readonly string[] Fidgets = ["fidget1", "fidget2", "fidget3"];

	[Property, Hide] public bool WideFlash { get; set; }

	TimeUntil _nextExposure;
	bool _firstDraw, _fidgetNext;
	Texture _photograph;
	Material _lcd;
	SkinnedModelRenderer _lcdView;
	bool _capturePending;
	bool _hasPhotograph;

	internal override string WorldModelPath => "models/weapons/camera/w_camera.mdl";
	internal override string DeploySequence => _firstDraw ? "draw_first" : "draw";

	internal override void Configure()
	{
		UsesAmmo = UsesClips = false;
		PrimaryDelay = ExposureTime;
		PrimaryAutomatic = false;
		HoldType = WeaponHolds.Melee;
		Handedness = WeaponHandedness.Right;
	}

	protected override void OnEquipped()
	{
		_firstDraw = Owner.IsValid() && !DrawnPlayers.TryGetValue( Owner, out _ );
		if ( _firstDraw ) DrawnPlayers.GetOrCreateValue( Owner );
		DeployTime = _firstDraw ? 49f / 30 : 29f / 30;
		_fidgetNext = false;
		base.OnEquipped();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( IsProxy || !IsActive || !Owner.IsValid() || Application.IsDedicatedServer ||
			ViewModel?.GetComponent<SkinnedModelRenderer>() is not { IsValid: true } view ) return;

		if ( _capturePending && Scene.Camera is { IsValid: true } camera )
		{
			_capturePending = false;
			CaptureView( camera );
		}
		if ( !_hasPhotograph || _lcdView == view ) return;

		var materials = view.Materials;
		for ( var i = 0; i < materials.Count; ++i )
		{
			var material = materials.GetOriginal( i );
			if ( material?.Name.EndsWith( "/diffusegay.bmp.vmat", System.StringComparison.OrdinalIgnoreCase ) != true ) continue;
			if ( !_lcd.IsValid() )
			{
				_lcd = material.CreateCopy();
				_lcd.SetFeature( "F_FULLBRIGHT", 1 );
				_lcd.Set( "Color", _photograph );
			}
			materials.SetOverride( i, _lcd );
			break;
		}
		_lcdView = view;
	}

	void CaptureView( CameraComponent camera )
	{
		_photograph ??= Texture.CreateRenderTarget().WithSize( PhotoSize, PhotoSize ).Create();
		var screen = camera.ScreenRect;
		var screenAxis = camera.FovAxis == CameraComponent.Axis.Vertical ? screen.Height : screen.Width;
		var crop = PhotoSize / System.MathF.Max( PhotoSize, screenAxis );
		var halfAngle = camera.FieldOfView * (System.MathF.PI / 360);
		var setup = new ViewSetup
		{
			Transform = Owner.EyeTransform,
			FieldOfView = System.MathF.Atan( System.MathF.Tan( halfAngle ) * crop ) * (360 / System.MathF.PI),
			ExcludeTags = new TagSet { "viewmodel" },
			EnableUI = false,
			EnableDebugOverlays = false
		};
		_hasPhotograph |= camera.RenderToTexture( _photograph, setup );
	}

	protected override void OnHolstered()
	{
		_capturePending = false;
		base.OnHolstered();
	}

	protected override void OnDestroy()
	{
		_photograph?.Dispose();
		base.OnDestroy();
	}

	internal override void PlayIdle( StudioWeaponView view )
	{
		if ( _fidgetNext ) view.Play( Fidgets[Game.Random.Int( 0, Fidgets.Length - 1 )] );
		else view.Play( "idle", idleAfter: Game.Random.Float( 5, 15 ) );
		_fidgetNext = !_fidgetNext;
	}

	public override bool CanSecondaryAttack() => false;

	public override void PrimaryAttack() => TakePhoto();

	[Rpc.Host( NetFlags.OwnerOnly )]
	void TakePhoto()
	{
		if ( !IsActive || !Owner.IsValid() || _nextExposure > 0 ||
			MapState.PlayerVitals( Owner ) is not { Health: > 0 } ) return;

		_nextExposure = ExposureTime;
		var eye = Owner.EyeTransform.ForwardRay;
		var origin = Owner.WorldPosition;
		ContentMount?.NpcAudio.Emit( "weapons/camera/take_photo.wav", origin, attenuation: 0.8f );
		ContentMount?.NpcAudio.Emit( "weapons/camera/flash_charge.wav", origin, attenuation: 0.8f );
		ShowExposure( origin );
		if ( WideFlash )
		{
			PhotographNearbyMonsters( eye );
			return;
		}

		var hit = Scene.Trace.Ray( eye, FocusDistance ).IgnoreGameObjectHierarchy( Owner.GameObject )
			.WithoutTags( "trigger", "playerclip" ).UseHitboxes().Run();
		if ( !hit.Hit ) return;
		foreach ( var spot in Scene.GetAllComponents<PhotoSpot>().ToArray() )
			if ( spot.IsValid() ) spot.Photograph( hit.EndPosition, Owner );
		foreach ( var npc in Scene.GetAllComponents<Npc>() )
			if ( (npc.GameObject.GetBounds().ClosestPoint( hit.EndPosition ) - hit.EndPosition).LengthSquared <=
				FocusedFlashRadius * FocusedFlashRadius )
				npc.Photograph();
	}

	void PhotographNearbyMonsters( Ray eye )
	{
		var forward = eye.Forward.WithZ( 0 ).Normal;
		foreach ( var npc in Scene.GetAllComponents<Npc>() )
		{
			var target = npc.GameObject.GetBounds().Center;
			var offset = target - eye.Position;
			if ( offset.LengthSquared > WideFlashDistance * WideFlashDistance ||
				forward.Dot( offset.WithZ( 0 ).Normal ) <= 0.5f ) continue;
			var trace = Scene.Trace.Ray( eye.Position, target ).IgnoreGameObjectHierarchy( Owner.GameObject )
				.WithoutTags( "trigger", "playerclip" ).Run();
			if ( !trace.Hit || trace.GameObject.GetComponentInParent<Npc>() == npc ) npc.Photograph();
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowExposure( Vector3 origin )
	{
		PostWeaponEvent( WeaponEvents.Attack );
		if ( Application.IsDedicatedServer ) return;
		if ( !IsProxy )
		{
			ViewModel?.GetComponent<StudioWeaponView>()?.OnAttack();
			_capturePending = true;
		}
		var flash = new GameObject( true, "Camera flash" ) { NetworkMode = NetworkMode.Never, WorldPosition = origin };
		var light = flash.AddComponent<PointLight>();
		light.LightColor = Color.White;
		light.Radius = 400;
		light.Shadows = false;
		flash.AddComponent<TemporaryEffect>().DestroyAfterSeconds = FlashLifetime;
	}
}
