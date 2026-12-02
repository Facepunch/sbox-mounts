using System;

namespace Source1.L4d;

public class Pistol : Firearm
{
	[Sync( SyncFlags.FromHost ), Change( nameof( OnPairedChanged ) )]
	public bool Paired { get; private set; }
	bool HasPair => Paired || this is DualPistols;

	protected override bool OnAdding( BaseInventoryComponent inventory )
	{
		var held = inventory.GetComponentsInChildren<Pistol>( true )
			.FirstOrDefault( p => p != this && p.Slot >= 0 && p.Inventory == inventory && !p.GameObject.IsDestroyed );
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
		var pair = GameObject.GetPrefab( "mount://l4d/entities/weapons/pistol_dual.prefab" ).GetComponent<DualPistols>( true );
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
	}

	internal override string SelectAttackClip( WeaponClips clips ) => HasPair
		? (Clip1 & 1) == 0 ? clips.Fire : clips.SecondaryFire
		: base.SelectAttackClip( clips );

	internal override string WorldMuzzleAttachment => HasPair
		? (Clip1 & 1) == 0 ? "muzzle_flash_l" : "muzzle_flash_r"
		: base.WorldMuzzleAttachment;
}

public sealed class DualPistols : Pistol { }
