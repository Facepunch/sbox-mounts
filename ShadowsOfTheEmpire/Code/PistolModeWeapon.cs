using Sandbox;
using System;

namespace ShadowsOfTheEmpire;

// Sandbox disables the old item before Holster. Keep the local pistol on the
// inventory so a direct mode change never tears down its animated scene model.
public abstract class PistolModeWeapon : BaseCombatWeapon
{
	const float Duration = 0.26f;
	// The USP prefab's ViewModel belongs to the running Sandbox game assembly.
	// Bind its movement once per local model and carry it through mode changes.
	delegate void PlaceModel( in CameraView view );
	PlaceModel placeModel;
	GameObject boundModel;
	float started;
	bool switching;
	GameObject worldPistol;
	double lastAttack = double.NegativeInfinity;
	float kickDuration;

	protected override void DestroyViewModel()
	{
		// BaseInventoryComponent sets ActiveItem before holstering the outgoing item.
		if ( ViewModel.IsValid() && Inventory.IsValid() && Inventory.ActiveItem is PistolModeWeapon next &&
			next != this && next.Inventory == Inventory && !next.ViewModel.IsValid() &&
			next.ViewModelPrefab == ViewModelPrefab )
		{
			next.ViewModel = ViewModel;
			next.boundModel = boundModel;
			next.placeModel = placeModel;
			boundModel = null;
			placeModel = null;
			ViewModel = null;
			next.switching = true;
			next.started = switching && Time.Now - started < Duration ? started : Time.Now;
			switching = false;
			return;
		}
		switching = false;
		boundModel = null;
		placeModel = null;
		base.DestroyViewModel();
	}

	protected override void CreateViewModel()
	{
		if ( ViewModel.IsValid() ) return;
		base.CreateViewModel();
		if ( !ViewModel.IsValid() || this is not FootWeapon || WeaponBank.Current is not { } bank ) return;
		BindPistol( ViewModel, bank.Pistol, bank.Muzzle, true );
		if ( Inventory.IsValid() ) ViewModel.SetParent( Inventory.GameObject, true );
	}

	protected override void OnDestroy()
	{
		// Only the current owner retains the viewmodel after a handoff.
		boundModel = null;
		placeModel = null;
		base.DestroyViewModel();
		base.OnDestroy();
	}

	protected override void CreateWorldModel()
	{
		base.CreateWorldModel();
		if ( WorldModel.IsValid() && this is FootWeapon && WeaponBank.Current is { } bank )
			worldPistol = BindPistol( WorldModel, bank.Pistol, bank.Muzzle, false );
	}

	protected override void DestroyWorldModel()
	{
		worldPistol = null;
		lastAttack = double.NegativeInfinity;
		kickDuration = 0;
		base.DestroyWorldModel();
	}

	// The stock pistol_fire gesture keeps playing through subsequent b_attack
	// events. Give only those follow-ups a visual impulse, keyed to actual shots.
	protected void WorldAttack()
	{
		if ( !worldPistol.IsValid() ) return;
		double now = Time.NowDouble;
		double gap = now - lastAttack;
		lastAttack = now;
		if ( gap < 0 || gap >= .65 ) return;
		kickDuration = Math.Clamp( (float)gap, .02f, .1f );
		worldPistol.LocalRotation = Rotation.FromPitch( -7 );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( kickDuration <= 0 || !worldPistol.IsValid() ) return;
		float remaining = Math.Clamp( 1 - (float)(Time.NowDouble - lastAttack) / kickDuration, 0, 1 );
		worldPistol.LocalRotation = Rotation.FromPitch( -7 * remaining * remaining );
		if ( remaining == 0 ) kickDuration = 0;
	}

	static GameObject BindPistol( GameObject instance, Model pistol, Vector3 tip, bool firstPerson )
	{
		var vm = instance.GetComponent<BaseWeaponModel>();
		var renderer = vm.Renderer;
		var root = firstPerson ? renderer.GetBoneObject( "weapon_root" ) : instance;
		if ( !root.IsValid() || pistol == null || pistol.IsError ) throw new InvalidOperationException();
		renderer.BodyGroups = 0;
		foreach ( var hands in instance.GetComponentsInChildren<SkinnedModelRenderer>( true ) )
			if ( hands.BoneMergeTarget == renderer ) hands.RenderType = ModelRenderer.ShadowRenderType.On;
		vm.EjectBrass = null;
		vm.MuzzleEffect = null;
		vm.TracerEffect = null;
		var gun = new GameObject( true, "PC pistol" );
		gun.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		gun.SetParent( root, false );
		gun.LocalTransform = global::Transform.Zero;
		var mesh = gun.AddComponent<ModelRenderer>();
		mesh.Model = pistol;
		var muzzle = new GameObject( true, "PC muzzle" );
		muzzle.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		// Keep the trace origin fixed to the original attachment during recoil.
		muzzle.SetParent( firstPerson ? gun : root, false );
		muzzle.LocalTransform = new Transform( tip, Rotation.Identity );
		vm.MuzzleGameObject = muzzle;
		if ( firstPerson )
		{
			mesh.RenderOptions.Game = false;
			mesh.RenderOptions.Overlay = true;
		}
		return gun;
	}


	internal static float Tilt( float seconds )
	{
		if ( seconds <= 0 || seconds >= Duration ) return 0;
		float wave = MathF.Sin( MathF.PI * seconds / Duration );
		return wave * wave;
	}

	protected override void PlaceViewModel( CameraComponent camera, in CameraView view )
	{
		if ( !ViewModel.IsValid() ) return;
		if ( boundModel != ViewModel )
		{
			boundModel = ViewModel;
			var model = ViewModel.GetComponent<BaseWeaponModel>();
			placeModel = model.IsValid()
				? TypeLibrary.GetType( model.GetType() )?.GetMethod( "Place" )?.CreateDelegate<PlaceModel>( model )
				: null;
		}
		if ( placeModel != null ) placeModel( in view );
		else base.PlaceViewModel( camera, in view );
		if ( !switching ) return;
		float seconds = Time.Now - started;
		if ( seconds >= Duration ) { switching = false; return; }
		var renderer = ViewModel.GetComponent<BaseWeaponModel>()?.Renderer;
		if ( !renderer.IsValid() ) return;
		var wrist = renderer.GetBoneObject( "hand_R" );
		if ( !wrist.IsValid() ) return;
		var pivot = wrist.WorldPosition;
		var amount = Tilt( seconds );
		var rotation = view.Rotation * Rotation.From( 5 * amount, 0, -18 * amount ) * view.Rotation.Inverse;
		ViewModel.WorldPosition = pivot + rotation * (ViewModel.WorldPosition - pivot);
		ViewModel.WorldRotation = rotation * ViewModel.WorldRotation;
	}
}
