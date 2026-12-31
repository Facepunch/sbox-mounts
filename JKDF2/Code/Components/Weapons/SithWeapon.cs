using System;

namespace SithEngine;

[Hide]
public abstract class SithWeapon : BaseCombatWeapon
{
	protected virtual string MountIdent => "jkdf2";
	protected SithMount ContentMount => Sandbox.Mounting.Directory.Get( MountIdent ) as SithMount;

	protected abstract string WeaponDisplayName { get; }
	protected abstract int WeaponSlot { get; }
	protected virtual int WeaponSlotOrder => 0;
	protected abstract string WeaponHoldType { get; }
	protected abstract string ViewModel3do { get; }
	protected abstract string WorldModel3do { get; }
	protected abstract string PickupModel3do { get; }

	protected virtual string AmmoResourcePath => null;
	protected virtual int AmmoPerShot => 1;
	protected virtual bool AllowPartialLastShot => true;
	protected virtual int WeaponStartingAmmo => 100;

	protected virtual float WeaponPrimaryDelay => 0.2f;
	protected virtual bool WeaponPrimaryAutomatic => true;
	protected virtual float WeaponSecondaryDelay => 0.5f;
	protected virtual bool WeaponSecondaryAutomatic => false;
	protected virtual float WeaponDeployTime => 0.5f;

	protected virtual string MountSoundWav => null;
	protected virtual string DismountSoundWav => "putweaponaway01.wav";
	protected virtual string FireSoundWav => null;
	protected virtual string OutSoundWav => "trprout.wav";

	protected virtual Vector3 FireOffsetSith => new( 0.0168f, 0.1896f, 0f );
	protected virtual float SpreadPitchDegrees => 0f;
	protected virtual float SpreadYawDegrees => 0f;

	protected virtual Vector3 ViewModelWaggleVec => new( 10f, 7f, 0f );
	protected virtual float ViewModelWaggleMag => 350f;
	protected virtual Vector3 ViewModelEyeOffset => new( 0f, 0f, -14.8f );
	protected virtual Vector3 ViewModelFineOffset => Vector3.Zero;
	protected virtual float ViewModelFov => 90f;

	protected virtual WeaponHandedness PreferredHandedness => WeaponHandedness.Both;
	protected virtual Vector3 WorldGripOffset => new( 0f, 0.5f, 3.5f );
	protected virtual Angles WorldGripAngles => new( -90f, 0f, 0f );

	protected SithCharacter OwnerCharacter => Owner.IsValid() ? Owner.GetComponent<SithCharacter>() : null;
	protected virtual bool IsSuppressingWaggle => false;

	private TimeSince _sinceLastFire = 10f;
	internal bool SuppressNextPickupSound { get; set; }

	internal void SetupPickup()
	{
		PreferredSlot = WeaponSlot;
		SlotOrder = WeaponSlotOrder;
		DisplayName = WeaponDisplayName;
		HoldType = WeaponHoldType;
		Handedness = PreferredHandedness;
		UsesAmmo = !string.IsNullOrWhiteSpace( AmmoResourcePath );
		UsesClips = false;
		StartingAmmo = WeaponStartingAmmo;
		PrimaryDelay = WeaponPrimaryDelay;
		PrimaryAutomatic = WeaponPrimaryAutomatic;
		SecondaryDelay = WeaponSecondaryDelay;
		SecondaryAutomatic = WeaponSecondaryAutomatic;
		DeployTime = WeaponDeployTime;
		BindAmmoTypes();
	}

	protected void BindAmmoTypes()
	{
		if ( !string.IsNullOrWhiteSpace( AmmoResourcePath ) )
			PrimaryAmmoType ??= GameResource.Load<BaseAmmoResource>( AmmoResourcePath );
	}

	protected override async Task OnLoad()
	{
		await base.OnLoad();
		if ( Networking.IsHost )
			return;

		await Sandbox.Mounting.Directory.Mount( MountIdent );
		if ( !IsValid )
			return;

		BindAmmoTypes();
		if ( GetComponent<SkinnedModelRenderer>( true ) is { } renderer &&
			(!renderer.Model.IsValid() || renderer.Model.IsError) &&
			ContentMount?.FindModelUrl( PickupModel3do ) is { } url )
		{
			renderer.Model = Model.Load( url );
		}
	}

	private void PlayPickupSoundForInventory( BaseInventoryComponent inventory )
	{
		var sndWav = SithWeaponCatalog.GetPickupSoundWav( GetType() );
		if ( string.IsNullOrWhiteSpace( sndWav ) || ContentMount?.FindSoundUrl( sndWav ) is not { } sndUrl )
			return;

		var pc = inventory.IsValid() ? inventory.GameObject.Components.GetInAncestorsOrSelf<PlayerController>() : null;
		SithPowerup.BroadcastPickupSound( sndUrl, pc?.GameObject, WorldPosition );
	}

	protected override bool OnAdding( BaseInventoryComponent inventory )
	{
		BindAmmoTypes();

		// Match by weapon type regardless of PrefabInstanceSource so NPC drops, pickups, and prefabs never duplicate.
		// Exclude self (BaseInventoryComponent.Pickup parents the clone under inventory before calling Add).
		bool alreadyOwned = inventory.Items.Any( item => item != this && item.Slot >= 0 && item.GetType() == GetType() );
		if ( alreadyOwned )
		{
			if ( UsesAmmo && !UsesClips && StartingAmmo > 0 && PrimaryAmmoType is not null )
			{
				int current = inventory.GetAmmo( PrimaryAmmoType );
				if ( current != int.MaxValue && current < PrimaryAmmoType.MaxReserve )
				{
					inventory.GiveAmmo( PrimaryAmmoType, StartingAmmo );
					PlayPickupSoundForInventory( inventory );
					GameObject.Destroy();
				}
			}
			return false;
		}

		return base.OnAdding( inventory );
	}

	protected override void OnAdded( BaseInventoryComponent inventory )
	{
		BindAmmoTypes();

		if ( Components.Get<SithPickupMotion>( FindMode.EverythingInSelf ) is { IsValid: true } motion )
			motion.Suspended = true;

		if ( UsesAmmo && !UsesClips && StartingAmmo > 0 && PrimaryAmmoType is not null &&
			inventory.GetAmmo( PrimaryAmmoType ) != int.MaxValue )
		{
			inventory.GiveAmmo( PrimaryAmmoType, StartingAmmo );
			StartingAmmo = 0;
		}

		bool suppressSound = SuppressNextPickupSound;
		SuppressNextPickupSound = false;
		if ( !suppressSound )
			PlayPickupSoundForInventory( inventory );

		base.OnAdded( inventory );
	}

	protected override void OnEquipped()
	{
		base.OnEquipped();

		if ( !Application.IsDedicatedServer && !IsProxy && Owner.IsValid() )
			PlayOwnerSound( MountSoundWav );
	}

	protected override void OnHolstered()
	{
		if ( !Application.IsDedicatedServer && !IsProxy && Owner.IsValid() )
			PlayOwnerSound( DismountSoundWav );

		base.OnHolstered();
	}

	protected override void CreateViewModel()
	{
		if ( ViewModel.IsValid() || IsProxy || Holder is not PlayerController )
			return;

		var mount = ContentMount;
		var url = mount?.FindModelUrl( ViewModel3do );
		if ( string.IsNullOrWhiteSpace( url ) )
			return;

		var model = Model.Load( url );
		if ( model is null || model.IsError )
			return;

		var go = new GameObject( GameObject, false, DisplayName );
		go.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved | GameObjectFlags.Absolute;
		go.Tags.Add( "firstperson", "viewmodel" );

		var renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.UseAnimGraph = false;
		renderer.RenderOptions.Game = false;
		renderer.RenderOptions.Overlay = true;
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;

		var vm = go.AddComponent<SithWeaponViewModel>();
		vm.Renderer = renderer;
		vm.MuzzleEffect = null;
		vm.EjectBrass = null;
		vm.TracerEffect = null;
		vm.EyeOffset = ViewModelEyeOffset;
		vm.FineOffset = ViewModelFineOffset;
		vm.ViewModelFov = ViewModelFov;
		vm.WaggleVec = ViewModelWaggleVec;
		vm.WaggleMag = ViewModelWaggleMag;
		vm.MuzzleLocalOffset = SithMount.ToSboxPoint( FireOffsetSith, mount.UnitScale ) + ViewModelEyeOffset;

		go.Enabled = true;
		ViewModel = go;
		vm.OnDeploy();
	}

	internal void RefreshWorldModel()
	{
		if ( IsHeld && IsActive )
			CreateWorldModel();
	}

	protected override void CreateWorldModel()
	{
		DestroyWorldModel();

		var mount = ContentMount;
		var url = mount?.FindModelUrl( WorldModel3do );
		if ( string.IsNullOrWhiteSpace( url ) || !HolderRenderer.IsValid() )
			return;

		var model = Model.Load( url );
		if ( model is null || model.IsError )
			return;

		var rhand = HolderRenderer.GetBoneObject( "k_rhand" );
		bool useSithHand = rhand.IsValid();
		var parent = useSithHand ? rhand : (HolderRenderer.GetBoneObject( HoldBone ) ?? GameObject);
		var charModel3do = useSithHand
			? (HolderRenderer.Components.GetInAncestors<SithCharacter>() ?? (Holder as Component)?.Components.Get<SithCharacter>( FindMode.EverythingInSelf ))?.Mannequin?.Model3do ?? "ky.3do"
			: null;

		var go = new GameObject( parent, false, DisplayName );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.LocalPosition = useSithHand ? mount.GetRightHandPivotOffset( charModel3do ) : WorldGripOffset;
		go.LocalRotation = useSithHand ? Rotation.Identity : Rotation.From( WorldGripAngles );

		var renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		go.Enabled = true;
		WorldModel = go;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();

		if ( GetComponent<SkinnedModelRenderer>( true ) is { } loose )
			loose.Enabled = !IsHeld;

		if ( Components.Get<SithPickupMotion>( FindMode.EverythingInSelf ) is { IsValid: true } motion )
			motion.Suspended = IsHeld;
	}

	protected override void PlaceViewModel( CameraComponent camera, in CameraView view )
	{
		if ( !ViewModel.IsValid() || ViewModel.GetComponent<SithWeaponViewModel>() is not { } vm )
			return;

		bool firing = IsSuppressingWaggle || _sinceLastFire < MathF.Max( 0.25f, WeaponPrimaryDelay * 1.5f );
		var vel = Owner.IsValid() ? Owner.Velocity : Vector3.Zero;
		vm.PlaceAndProject( camera, view, vel, firing );
	}

	public override bool HasPrimaryAmmo()
	{
		if ( !IsHeld || !UsesAmmo || PrimaryAmmoType is null )
			return true;

		return AllowPartialLastShot ? Ammo1 >= 1 : Ammo1 >= AmmoPerShot;
	}

	protected bool ConsumeShotAmmo()
	{
		if ( !IsHeld || !UsesAmmo || PrimaryAmmoType is null )
			return true;

		int cost = AllowPartialLastShot ? Math.Min( AmmoPerShot, Ammo1 ) : AmmoPerShot;
		return cost > 0 && TakePrimaryAmmo( cost );
	}

	public override void DryFire()
	{
		if ( !Application.IsDedicatedServer )
			PlayOwnerSound( OutSoundWav );

		WeaponModel?.OnDryFire();
		SetNextFire( 0.25f );
	}

	protected Ray ComputeSpreadAimRay()
	{
		var owner = Owner;
		var eye = owner.IsValid() ? owner.EyeTransform : AimRay.Position == default ? WorldTransform : new Transform( AimRay.Position, Rotation.LookAt( AimRay.Forward ) );
		var sightRay = (owner.IsValid() && owner.ThirdPerson && AimRay.Forward.LengthSquared > 1e-4f)
			? AimRay
			: new Ray( eye.Position, eye.Forward );
		var aimTarget = Scene.Trace.Ray( sightRay, 4096f )
			.WithCollisionRules( "bullet" )
			.WithoutTags( "playercontroller" )
			.IgnoreGameObjectHierarchy( owner.IsValid() ? owner.GameObject : GameObject )
			.Run()
			.EndPosition;

		float scale = ContentMount?.UnitScale ?? 400f;
		var localMuzzle = SithMount.ToSboxPoint( FireOffsetSith, scale );
		// FireOffsetSith is relative to player origin; subtract eye offset z to position relative to eye.
		localMuzzle.z += ViewModelEyeOffset.z * 0.35f;

		var desiredMuzzle = eye.Position + eye.Rotation * localMuzzle;
		var wallCheck = Scene.Trace.Ray( eye.Position, desiredMuzzle )
			.WithCollisionRules( "bullet" )
			.WithoutTags( "playercontroller" )
			.IgnoreGameObjectHierarchy( owner.IsValid() ? owner.GameObject : GameObject )
			.Run();
		var spawnPos = wallCheck.Hit ? wallCheck.EndPosition - (desiredMuzzle - eye.Position).Normal * 1f : desiredMuzzle;

		var toTarget = aimTarget - spawnPos;
		var baseDir = toTarget.Dot( sightRay.Forward ) > 0f ? toTarget.Normal : sightRay.Forward;

		float pitchErr = SpreadPitchDegrees > 0f ? (Game.Random.Float( 0f, 1f ) - 0.5f) * SpreadPitchDegrees : 0f;
		float yawErr = SpreadYawDegrees > 0f ? (Game.Random.Float( 0f, 1f ) - 0.5f) * SpreadYawDegrees : 0f;
		var finalDir = (Rotation.LookAt( baseDir, Vector3.Up ) * Rotation.From( pitchErr, yawErr, 0f )).Forward;

		return new Ray( spawnPos, finalDir );
	}

	protected void NotifyFired()
	{
		_sinceLastFire = 0f;
	}

	protected SoundHandle PlayOwnerSound( string wavName, float volume = 1f, float minDist = 400f, float maxDist = 1600f, Vector3 localOffset = default )
	{
		if ( string.IsNullOrWhiteSpace( wavName ) || ContentMount is not { } mount )
			return null;

		var url = mount.FindSoundUrl( wavName );
		if ( string.IsNullOrWhiteSpace( url ) )
			return null;

		var entity = Owner.IsValid() ? Owner.GameObject : GameObject;
		bool isLocal = Owner.IsValid() && !Owner.IsProxy;
		bool isFp = isLocal && !Owner.ThirdPerson;
		var offset = localOffset == default ? Vector3.Up * 56f : localOffset;
		return SithMount.PlaySoundOnEntity( url, entity, volume, isLocal, isFp, minDist, maxDist, offset );
	}

	protected void MaintainOwnerLoop( ref SoundHandle handle, SoundFile file, float volume = 1f, float minDist = 400f, float maxDist = 1600f, Vector3 localOffset = default )
	{
		if ( file is null )
			return;

		var entity = Owner.IsValid() ? Owner.GameObject : GameObject;
		bool isLocal = Owner.IsValid() && !Owner.IsProxy;
		bool isFp = isLocal && !Owner.ThirdPerson;
		var offset = localOffset == default ? Vector3.Up * 56f : localOffset;
		SithMount.MaintainLoopOnEntity( ref handle, file, entity, volume, isLocal, isFp, minDist, maxDist, offset );
	}

	protected SoundHandle PlayMountSound( string wavName, Vector3? position = null, float volume = 1f )
	{
		if ( string.IsNullOrWhiteSpace( wavName ) || ContentMount is not { } mount )
			return null;

		var url = mount.FindSoundUrl( wavName );
		if ( string.IsNullOrWhiteSpace( url ) )
			return null;

		return SithMount.PlaySoundAtPosition( url, position ?? (Owner.IsValid() ? Owner.EyePosition : WorldPosition), volume );
	}

	protected void SpawnMuzzleFlash( Vector3 pos, Color color, float radius = 140f, float duration = 0.1f )
	{
		if ( Application.IsDedicatedServer || Scene is null )
			return;

		var go = new GameObject( true, "SithMuzzleFlash" ) { WorldPosition = pos };
		var flash = go.AddComponent<SithMuzzleFlashLight>();
		flash.LightColor = color;
		flash.Radius = radius;
		flash.Lifetime = duration;
	}

	protected override bool OnDrop()
	{
		var player = Owner;
		if ( !player.IsValid() )
			return base.OnDrop();

		var inv = Inventory ?? player.Components.Get<BaseInventoryComponent>( FindMode.EverythingInSelfAndDescendants );
		BindAmmoTypes();

		if ( UsesAmmo && !UsesClips && PrimaryAmmoType is not null && inv.IsValid() )
		{
			int available = inv.GetAmmo( PrimaryAmmoType );
			StartingAmmo = available == int.MaxValue
				? WeaponStartingAmmo
				: inv.TakeAmmo( PrimaryAmmoType, WeaponStartingAmmo );
		}
		else
		{
			StartingAmmo = 0;
		}

		var eye = player.EyeTransform;
		var velocity = player.Velocity + eye.Forward * 200f + Vector3.Up * 100f;
		Network.DropOwnership();
		GameObject.SetParent( null, true );
		GameObject.Enabled = true;
		WorldPosition = eye.Position + eye.Forward * 48f;
		WorldRotation = Rotation.FromYaw( eye.Rotation.Yaw() );
		Slot = -1;

		var motion = Components.Get<SithPickupMotion>( FindMode.EverythingInSelf ) ?? GameObject.AddComponent<SithPickupMotion>();
		motion.LaunchDropArc( velocity );
		return true;
	}

	protected override void OnDestroy()
	{
		DestroyViewModel();
		DestroyWorldModel();
		base.OnDestroy();
	}
}

[Hide]
public sealed class SithMuzzleFlashLight : Component
{
	[Property] public Color LightColor { get; set; } = new Color( 1f, 0.4f, 0.1f );
	[Property] public float Radius { get; set; } = 140f;
	[Property] public float Lifetime { get; set; } = 0.1f;

	private PointLight _light;
	private float _age;

	protected override void OnStart()
	{
		_light = GameObject.AddComponent<PointLight>();
		_light.Radius = Radius;
		_light.LightColor = LightColor * 2.2f;
	}

	protected override void OnUpdate()
	{
		_age += Time.Delta;
		float t = Math.Clamp( _age / MathF.Max( 0.02f, Lifetime ), 0f, 1f );
		if ( _light.IsValid() )
			_light.LightColor = LightColor * (2.2f * (1f - t));

		if ( _age >= Lifetime )
			GameObject.Destroy();
	}
}
