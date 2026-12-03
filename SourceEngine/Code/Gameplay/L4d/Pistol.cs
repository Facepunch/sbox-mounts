using System;

namespace Source1.L4d;

public class Pistol : Firearm
{
	[Sync( SyncFlags.FromHost ), Change( nameof( OnPairedChanged ) )]
	public bool Paired { get; private set; }
	bool HasPair => Paired || this is DualPistols;
	const string Pickup = "Dual_Pistol_Pickup";
	internal override IEnumerable<(string Name, bool Loop)> AdditionalViewSequences => HasPair ? [(Pickup, false)] : [];

	protected override bool OnAdding( BaseInventoryComponent inventory )
	{
		var held = inventory.GetComponentsInChildren<Pistol>( true )
			.FirstOrDefault( p => p != this && MountContent.OfWeapon( p ) == MountContent.OfWeapon( this ) && p.Slot >= 0 && p.Inventory == inventory && !p.GameObject.IsDestroyed );
		if ( held is null ) return base.OnAdding( inventory );
		if ( held.HasPair ) return false;

		var rounds = (held.Clip1 < 0 ? held.ClipMaxSize : held.Clip1) + (Clip1 < 0 ? ClipMaxSize : Clip1);
		held.CancelReload();
		held.Paired = true;
		held.Clip1 = Math.Min( rounds, held.ClipMaxSize );
		GameObject.Destroy();
		return false;
	}

	void OnPairedChanged( bool previous, bool paired )
	{
		if ( !paired ) return;
		var pair = GameObject.GetPrefab( $"mount://{MountContent.OfWeapon( this )}/entities/weapons/pistol_dual.prefab" )?.GetComponent<DualPistols>( true );
		if ( pair is null ) return;
		ViewModelPrefab = pair.ViewModelPrefab;
		WorldModelPrefab = pair.WorldModelPrefab;
		HoldType = pair.HoldType;
		ReleaseHold();
		HoldGraph = pair.HoldGraph;
		DisplayName = pair.DisplayName;
		DisplayIcon = pair.DisplayIcon;
		ClipMaxSize = pair.ClipMaxSize;
		var model = DroppedGameObject?.GetComponent<MountedModel>( true );
		if ( model.IsValid() ) model.ChangeModel( pair.DroppedGameObject.GetComponent<MountedModel>( true ).ModelPath );
		ResetWeaponSetup();
		_ = WeaponSetup.ConfigureWeapon( this );
		if ( !IsActive ) return;
		DestroyViewModel();
		CreateViewModel();
		CreateWorldModel();
		(WeaponModel as ViewModel)?.PlaySequence( Pickup );
	}

	bool _localShotLeft;

	public override void PrimaryAttack()
	{
		// The owning client's magazine can still show the unspent round while its shot plays.
		_localShotLeft = (Clip1 & 1) != 0;
		base.PrimaryAttack();
	}

	internal override string SelectAttackClip( WeaponClips clips ) => HasPair
		? FiringLeft ? clips.Fire : clips.SecondaryFire
		: base.SelectAttackClip( clips );

	protected override void DrawTracer( Vector3 start, Vector3 end )
	{
		if ( HasPair && FiringLeft && WeaponModel is ViewModel view && view.Renderer.GetAttachment( "muzzle_flash2" ) is { } muzzle )
			start = view.DrawnPoint( muzzle.Position );
		base.DrawTracer( start, end );
	}

	bool FiringLeft => IsProxy ? (Clip1 & 1) == 0 : _localShotLeft;
	internal override string WorldMuzzleAttachment => HasPair ? FiringLeft ? "muzzle_flash_l" : "muzzle_flash_r" : base.WorldMuzzleAttachment;
	internal override string WorldShellAttachment => HasPair ? FiringLeft ? "shell_l" : "shell_r" : base.WorldShellAttachment;
}

public sealed class DualPistols : Pistol { }
