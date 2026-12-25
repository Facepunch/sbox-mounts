using Sandbox;

namespace SourceEngine2.CounterStrike2;

public abstract class Weapon : BaseCombatWeapon, BaseCombatWeapon.IEvents
{
	[Property] public bool ShowCrosshair { get; set; } = true;

	public override void DrawCrosshair( Painter painter, Vector2 center )
	{
		if ( ShowCrosshair ) Crosshair.Draw( painter, center, Scene.Camera.ScreenRect.Height );
	}

	public enum Gesture : byte
	{
		None, Draw, Draw2, Shoot, ShootLeft, ShootAlt, ShootLeftLast, ShootRightLast,
		Reload, ReloadEmpty, Reload2, Reload2Empty, Cancel, Attach, Detach,
		LightMiss1, LightMiss2, LightHit1, LightHit2, LightBackstab, LightBackstab2, HeavyMiss, HeavyMissAlt, HeavyHit, HeavyBackstab,
		PullPin, Throw, Toss, Plant
	}

	[Property, Feature( "WorldModel" )] public Sandbox.Animation.Graph HoldGraph { get; set; }
	SkinnedModelRenderer holdBody;
	private protected Gesture PendingGesture { get; set; }

	void BaseCombatWeapon.IEvents.OnWeaponEvent( BaseCombatWeapon weapon, string name )
	{
		if ( weapon != this ) return;
		bool spent = this is Firearm { FrontMagazineUsed: true };
		if ( name == WeaponEvents.Deploy ) PendingGesture = spent ? Gesture.Draw2 : Gesture.Draw;
		if ( name == WeaponEvents.Reload )
			PendingGesture = spent
				? (Clip1 == 0 ? Gesture.Reload2Empty : Gesture.Reload2)
				: (Clip1 == 0 ? Gesture.ReloadEmpty : Gesture.Reload);
		if ( name == WeaponEvents.ReloadCancel ) PendingGesture = Gesture.Cancel;
	}

	protected override void CreateWorldModel()
	{
		base.CreateWorldModel();
		if ( WorldModel?.GetComponent<WeaponModel>() is { } model ) model.Weapon = this;
	}

	protected override void UpdateBodyAnimations( SkinnedModelRenderer body )
	{
		base.UpdateBodyAnimations( body );
		if ( body != holdBody ) ReleaseHold();
		if ( !IsActive ) return;
		UpdateHeldAnimation( body );
		UpdateHoldPose( body );
		PendingGesture = Gesture.None;
	}

	void UpdateHoldPose( SkinnedModelRenderer body )
	{
		if ( HoldGraph is not { IsError: false } || body.Model?.ResourcePath != "models/citizen_human/human.vmdl" ) return;
		var slots = body.Animation.ExternalGraphs;
		if ( !slots.Contains( "hold_pose" ) ) return;
		var parameters = body.Animation.Parameters;
		if ( !slots.IsConnected( "hold_pose" ) )
		{
			slots.Connect( "hold_pose", HoldGraph );
			parameters.TrySet( "hold_pose_pitch_weight", 1f );
			holdBody = body;
		}
		if ( holdBody != body ) return;
		parameters.TrySet( "holdtype", WeaponHolds.None );
		parameters.TrySet( "holdtype_pose", (float)PendingGesture );
		if ( this is Firearm gun ) parameters.TrySet( "speed_reload", gun.ReloadSpeed );
		if ( IncrementalReloading ) parameters.TrySet( "b_reloading", IsReloading );
	}

	void UpdateHeldAnimation( SkinnedModelRenderer body )
	{
		if ( WorldModel?.GetComponent<WeaponModel>()?.Renderer is { } held && held.Animation.IsValid )
		{
			var weapon = held.Animation.Parameters;
			weapon.TrySet( "holdtype_pose", (float)PendingGesture );
			if ( this is Firearm heldGun ) weapon.TrySet( "speed_reload", heldGun.ReloadSpeed );
			if ( IncrementalReloading ) weapon.TrySet( "b_reloading", IsReloading );
			if ( body.Animation.IsValid && body.Animation.Parameters.TryGetFloat( "duck", out var duck ) ) weapon.TrySet( "duck", duck );
		}
	}

	void ReleaseHold()
	{
		if ( holdBody.IsValid() && holdBody.Animation.ExternalGraphs.IsConnected( "hold_pose" ) )
		{
			holdBody.Animation.ExternalGraphs.Disconnect( "hold_pose" );
			holdBody.Animation.Parameters.TrySet( "holdtype_pose", 0f );
			if ( this is Firearm ) holdBody.Animation.Parameters.TrySet( "speed_reload", 1f );
			if ( IncrementalReloading ) holdBody.Animation.Parameters.TrySet( "b_reloading", false );
		}
		holdBody = null;
	}

	protected override void OnHolstered()
	{
		ReleaseHold();
		base.OnHolstered();
	}

	protected override void OnDisabled()
	{
		ReleaseHold();
		base.OnDisabled();
	}

	[Property] public ModelRenderer Pickup { get; set; }
	[Property] public float DroppedScale { get; set; } = 1;
	[Property] public float MaxSpeed { get; set; }
	// Reload doubles as inspect when there is nothing to reload. Never take a fire or reload input.
	protected override void Think()
	{
		if ( Input.Pressed( "reload" ) && !Input.Down( "attack1" ) && !Input.Down( "attack2" )
			&& !IsReloading && (!UsesClips || Clip1 == ClipMaxSize) )
			View?.Inspect( true );
		if ( Input.Released( "reload" ) ) View?.Inspect( false );
	}

	protected virtual (float MaxSpeed, float Weight) ViewMovement => (MaxSpeed, 1);
	protected WeaponModel View => ViewModel?.GetComponent<WeaponModel>();

	protected override void PlaceViewModel( CameraComponent camera, in CameraView view )
	{
		if ( !ViewModel.IsValid() || !Owner.IsValid() ) return;
		var motion = Owner.GetOrAddComponent<ViewMotion>();
		var (limit, weight) = ViewMovement;
		ViewModel.WorldTransform = motion.Place( camera, view, Owner, limit, weight );
	}

	protected override void OnEnabled()
	{
		base.OnEnabled();
		UpdatePickup();
	}

	protected override void OnParentChanged( GameObject oldParent, GameObject newParent )
	{
		base.OnParentChanged( oldParent, newParent );
		UpdatePickup();
	}

	void UpdatePickup()
	{
		if ( Pickup.IsValid() ) Pickup.GameObject.Enabled = !IsHeld;
	}

	protected override bool OnDrop()
	{
		var player = Owner;
		if ( !player.IsValid() ) return base.OnDrop();
		var eye = player.EyeTransform;
		var rotation = Rotation.FromYaw( eye.Rotation.Yaw() );
		var bounds = GetComponent<ModelCollider>( true )?.Model?.PhysicsBounds ?? Pickup.Model.Bounds;
		bounds *= DroppedScale;
		var trace = Scene.Trace.Box( bounds, eye.Position, eye.Position + rotation.Forward * 48 )
			.Rotated( rotation ).IgnoreGameObjectHierarchy( player.GameObject ).WithoutTags( "trigger" ).Run();

		// The pickup's origin can be well off centre. Leave room for the stock and the player's capsule.
		if ( trace.StartedSolid || trace.Distance + bounds.Mins.x < player.BodyRadius * 0.5f * player.WorldScale.x ) return false;
		if ( !base.OnDrop() ) return false;
		WorldTransform = new Transform( trace.EndPosition, rotation, Vector3.One * DroppedScale );
		if ( GetComponent<Rigidbody>( true ) is { } body ) body.Velocity = player.Velocity + eye.Forward * 200;
		return true;
	}

	protected override SceneTrace BulletTrace( Ray ray, float distance, float radius ) =>
		base.BulletTrace( ray, distance, radius ).WithCollisionRules( "bullet" );
}
