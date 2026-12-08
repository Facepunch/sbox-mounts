using Sandbox;
using System.Linq;

namespace UnrealEngine2.Postal2.Weapons;

public abstract partial class Weapon : BaseCombatWeapon, Component.ICollisionListener
{
	[Property] public Texture CrosshairTexture { get; set; }
	[Property] public Color CrosshairTint { get; set; }
	[Property] public float CrosshairScale { get; set; }
	[Property] public bool HideCrosshairOnReload { get; set; }
	protected virtual Color CurrentCrosshairTint => CrosshairTint;

	public override void DrawCrosshair( Painter painter, Vector2 center )
	{
		if ( CrosshairTexture is not { IsError: false } texture || (HideCrosshairOnReload && IsReloading) ) return;
		var size = new Vector2( texture.Width, texture.Height ) * CrosshairScale;
		painter.Texture( texture, new Rect( center - size * 0.5f, size ), CurrentCrosshairTint );
	}

	public readonly record struct SpeechLine( string Path, float Duration )
	{
		public SoundFile LoadSound() => Path is null || Application.IsHeadless ? null : SoundFile.Load( Path );
	}
	internal const float FireTweenDuration = 0.05f;
	public record struct SightThreat( byte Rank, float RecognitionDistance, bool Gross = false, bool Melee = false, float? TraceDistance = null );
	[Property] public SightThreat Threat { get; set; }
	[Property] public bool CanBlockMelee { get; set; }
	[Property] public bool BumpStartsFight { get; set; }
	public bool Violent => Threat.Rank > 0;
	internal virtual bool IsFiring => false;
	[Property] public bool CanDrop { get; set; } = true;
	public sealed record ZombieGrabSettings( float Chance, float SearchRadius, float GrabRadius );
	[Property] public ZombieGrabSettings ZombieGrab { get; set; }
	[Property] public string FetchAnimalClass { get; set; }
	[Property] public bool CanDropMultiplayer { get; set; } = true;
	[Property] public Vector3 ViewOffset { get; set; }
	[Property] public string SelectSoundPath { get; set; }
	[Property] public string HolsterSoundPath { get; set; }
	[Property] public ModelRenderer PickupRenderer { get; set; }

	// A proxy's third-person camera belongs to the local viewer. Use the remote holder's eyes.
	public override Ray AimRay => Holder is PlayerController { IsProxy: true } player ? player.EyeTransform.ForwardRay : base.AimRay;

	protected Ray ThrowRay( Vector3 offset, Vector3 direction ) => Holder is Npcs.MountedPawn pawn
		? pawn.WeaponAim( offset )
		: new Ray( AimRay.Position + Rotation.LookAt( direction ) * offset, direction );

	protected override void CreateWorldModel()
	{
		base.CreateWorldModel();
		if ( Holder is Npcs.MountedPawn npc && WorldModel.IsValid() && npc.Renderer.GetBoneObject( npc.WeaponBone ) is { } hand )
		{
			WorldModel.Parent = hand;
			WorldModel.LocalTransform = global::Transform.Zero;
		}
	}

	[Property] public int? MultiplayerPickupAmmo { get; set; }
	[Property] public bool MagazineOnlyPickup { get; set; }
	[Sync( SyncFlags.FromHost )] protected int? droppedReserve { get; set; }

	GameObject thrower;

	int PickupRounds => droppedReserve ?? (Networking.IsActive ? MultiplayerPickupAmmo ?? StartingAmmo : StartingAmmo);

	protected override bool OnAdding( BaseInventoryComponent inventory )
	{
		if ( !MagazineOnlyPickup )
		{
			if ( PrimaryAmmoType is not null ) StartingAmmo = PickupRounds;
			return base.OnAdding( inventory );
		}

		// A duplicate reloadable donates the pickup's loose rounds, independently of its magazine.
		if ( !inventory.Items.Any( item => item != this && item.GetType() == GetType() && item.GameObject.PrefabInstanceSource == GameObject.PrefabInstanceSource ) )
			return true;
		if ( inventory.GetAmmo( PrimaryAmmoType ) < MaxReserveAmmo )
		{
			inventory.GiveAmmo( PrimaryAmmoType, PickupRounds );
			GameObject.Destroy();
		}
		return false;
	}

	protected override void OnAdded( BaseInventoryComponent inventory )
	{
		thrower = null;
		if ( UsesAmmo && PrimaryAmmoType is not null && inventory.GetAmmo( PrimaryAmmoType ) != int.MaxValue )
		{
			if ( !MagazineOnlyPickup || droppedReserve.HasValue )
				inventory.GiveAmmo( PrimaryAmmoType, PickupRounds );
			droppedReserve = 0;
			StartingAmmo = 0;
		}
		base.OnAdded( inventory );
	}

	protected Vector3 HolderCenter => Holder is PlayerController player
		? player.WorldTransform.PointToWorld( Vector3.Up * (player.CurrentHeight * 0.5f) )
		: Attacker.WorldPosition;

	protected bool HasProjectileClearance( Vector3 position )
	{
		var trace = Scene.Trace.Ray( position, HolderCenter ).IgnoreGameObjectHierarchy( Attacker ).WithoutTags( "trigger" ).Run();
		return !(trace.Hit || trace.StartedSolid) || trace.Body is { BodyType: not PhysicsBodyType.Static };
	}

	protected float StartTimedShot( float speedVariation, bool? leftHand = null )
	{
		float extra = Game.Random.Float( 0, speedVariation );
		float delay = FireTweenDuration + PrimaryDelay / (1 + extra);
		if ( leftHand == true ) SetNextPrimaryFire( delay );
		else if ( leftHand == false ) SetNextSecondaryFire( delay );
		else SetNextFire( delay );
		var model = leftHand == true ? LeftView : WeaponModel;
		model?.Renderer?.Animation.Parameters.TrySet( "fire_speed_extra", extra );
		if ( leftHand == true ) PlayLeftAttack();
		else ShootEffects();
		return extra;
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void PlayLeftAttack()
	{
		PostWeaponEvent( WeaponEvents.Attack );
		PlayAttackSound();
		LeftView?.OnAttack();
	}

	internal static bool IsFlesh( Surface surface ) => surface is not null &&
		(surface.ResourcePath == "surfaces/flesh.surface" || surface.BaseSurface == "surfaces/flesh.surface" || surface.HasTag( "flesh" ));

	protected SceneTraceResult TraceWithDeviation( Ray ray, float reach, float deviation )
	{
		var direction = ray.Forward * reach;
		if ( deviation > 0 )
		{
			// The weapon varies the trace endpoint independently along each view axis.
			var aim = Rotation.LookAt( ray.Forward );
			direction += aim.Right * Game.Random.Float( -deviation, deviation ) + aim.Up * Game.Random.Float( -deviation, deviation );
		}
		return BulletTrace( new Ray( ray.Position, direction.Normal ), direction.Length, 0 ).Run();
	}

	protected virtual float ViewFov( float aspect ) => aspect <= 1.8f ? 23 * aspect + 36.333333f : 139.666666f - 99.555555f / aspect;

	protected override void PlaceViewModel( CameraComponent camera, in CameraView view )
	{
		base.PlaceViewModel( camera, view );
		if ( !ViewModel.IsValid() ) return;

		var rect = camera.ScreenRect;
		float aspect = rect.Height > 0 ? rect.Width / rect.Height : Screen.Aspect;
		// POSTAL 2 draws the weapon with a separate horizontal FOV that varies with aspect ratio.
		float fov = ViewFov( aspect );
		float tangent = System.MathF.Tan( (view.FieldOfView * 0.5f).DegreeToRadian() );
		if ( camera.FovAxis == CameraComponent.Axis.Vertical ) tangent *= aspect;
		float stretch = tangent / System.MathF.Tan( (fov * 0.5f).DegreeToRadian() );
		var scale = new Vector3( 1, stretch, stretch );
		ViewModel.WorldScale = scale;
		ViewModel.WorldRotation = view.Rotation * cameraKick.Inverse;
		ViewModel.WorldPosition += ViewModel.WorldRotation * (ViewOffset * (90f / fov) * scale);
		// The camera already carries the full walking bob.
		if ( Motion is not null ) ViewModel.WorldPosition += walkBob.WithZ( walkBob.z * 0.55f ) * (Motion.Damping - 1);
	}

	protected BaseWeaponModel LeftView { get; private set; }

	protected void UpdateLeftView( bool active )
	{
		if ( !ViewModel.IsValid() ) return;
		if ( !active )
		{
			if ( LeftView.IsValid() ) LeftView.GameObject.Destroy();
			return;
		}
		if ( LeftView.IsValid() ) return;
		var left = ViewModelPrefab.Clone( new CloneConfig { Parent = ViewModel, StartEnabled = false } );
		left.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		left.Tags.Add( "firstperson", "viewmodel" );
		left.LocalTransform = new Transform( Vector3.Zero.WithY( -2 * ViewOffset.y ), Rotation.Identity, new Vector3( 1, -1, 1 ) );
		left.Enabled = true;
		LeftView = left.GetComponent<BaseWeaponModel>();
		LeftView?.OnDeploy();
	}

	protected override bool OnDrop()
	{
		var inventory = Inventory;
		var player = Holder as PlayerController;
		if ( !CanDrop || (Networking.IsActive && !CanDropMultiplayer) || !base.OnDrop() ) return false;
		if ( !player.IsValid() )
		{
			if ( ZombieGrab is not null ) thrower = inventory?.GameObject;
			return true;
		}

		// Release from the pawn's upper body and throw along the view direction, including pitch.
		thrower = player.GameObject;
		var eyes = player.EyeTransform.Rotation;
		WorldRotation = Rotation.FromYaw( eyes.Angles().yaw );
		WorldPosition = player.WorldPosition + Vector3.Up * (player.CurrentHeight * 0.5f + player.BodyRadius)
			+ WorldRotation.Forward * (0.3f * player.BodyRadius);
		if ( GetComponent<Rigidbody>() is { } body )
			body.Velocity = eyes.Forward * (800 * Units.InchesPerUnit);
		if ( PrimaryAmmoType is null || !UsesAmmo ) return true;

		// The last weapon using a pool takes the remaining rounds with it.
		int rounds = inventory.GetAmmo( PrimaryAmmoType );
		if ( rounds != int.MaxValue && !inventory.Items.OfType<BaseCombatWeapon>().Any( weapon => weapon.PrimaryAmmoType == PrimaryAmmoType ) )
		{
			droppedReserve = rounds;
			inventory.SetAmmo( PrimaryAmmoType, 0 );
		}
		return true;
	}

	void ICollisionListener.OnCollisionStart( Collision collision ) => Npcs.MountedPawn.OnPickupCollision( this, collision, ref thrower );

	protected override void OnEquipped()
	{
		PlayHolderSound( SelectSoundPath );
		base.OnEquipped();
	}

	protected override void OnHolstered()
	{
		ResetViewMotion();
		PlayHolderSound( HolsterSoundPath );
		base.OnHolstered();
	}

	protected void PlayHolderSound( string path )
	{
		if ( !Application.IsHeadless && path is not null ) PlayHolderSound( SoundFile.Load( path ) );
	}

	protected SoundHandle PlayHolderSound( SoundFile sample )
	{
		if ( Application.IsDedicatedServer || sample is null ) return null;
		var handle = Sound.PlayFile( sample );
		if ( handle.IsValid() ) handle.Position = Holder?.GameObject.WorldPosition ?? WorldPosition;
		return handle;
	}

	TimeUntil nextSightReport;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( PickupRenderer.IsValid() ) PickupRenderer.Enabled = !IsHeld || Holder is Npcs.MountedPawn { Mouth: { } mouth } && GameObject.Parent == mouth;
		if ( !Networking.IsHost || !IsActive || Holder is not PlayerController player || (Threat.Rank == 0 && !Threat.Gross && this is not (GasCan or CowHeadWeapon or Urethra)) || Threat.RecognitionDistance <= 0 || nextSightReport > 0 ) return;
		nextSightReport = 0.5f;
		foreach ( var obj in Scene.FindInPhysics( new Sphere( player.WorldPosition, 2 * Threat.RecognitionDistance ) ) )
			obj.GetComponent<Npcs.MountedPawn>()?.NoticeDrawnWeapon( this );
	}
}
