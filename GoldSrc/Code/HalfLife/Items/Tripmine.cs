namespace GoldSrc.HalfLife;

[Title( "Laser Tripmine" ), Category( "Half-Life" )]
[WeaponPickup( "tripmine", "tripmines", 5, WeaponBucket.Explosive, 3, SelectionBucket = 4, PickupModel = "v_tripmine", PreviewModel = "p_tripmine" )]
public sealed class Tripmine : ClassicTripmine;

[Hide]
public abstract class ClassicTripmine : ProjectileWeapon
{
	internal override string ShotSequence => "draw";
	internal override (string Name, float? Delay) IdleAnimation => Game.Random.Float( 0, 1 ) switch
	{
		<= 0.25f => ("idle1", 3),
		<= 0.75f => ("idle2", 2),
		_ => ("fidget", 100f / 30)
	};
	public override Ray AimRay => Owner.IsValid() ? Owner.EyeTransform.ForwardRay : base.AimRay;

	internal override void Configure()
	{
		HoldType = WeaponHolds.Throwable;
		PrimaryDelay = 0.3f;
		UsesClips = false;
		StartingAmmo = 1;
	}

	internal override void PosePickup( SkinnedModelRenderer renderer ) => PlacedCharge.PoseMine( renderer, "ground" );

	internal override bool Release( Ray ray )
	{
		var hit = Scene.Trace.Ray( ray, 128 ).IgnoreGameObjectHierarchy( Owner.GameObject ).Run();
		return CanPlace( hit ) && PlacedCharge.Attach( Owner, hit, Definition.Mount == "hl1" ? null : ContentMount );
	}

	protected static bool CanPlace( SceneTraceResult hit ) => hit.Hit && !hit.StartedSolid &&
		hit.GameObject?.GetComponentInParent<GoldSrc.Maps.WallBrush>() is not { Conveyor: true, VisualOnly: false };

	protected virtual bool CanRetire => true;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Networking.IsHost && IsActive && IsHeld && !HasPrimaryAmmo() && CanRetire ) Inventory.Remove( this );
	}
}
