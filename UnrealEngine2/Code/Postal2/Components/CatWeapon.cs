using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public abstract class CatWeapon : Weapon
{
	[Property] public GameObject CatPickupPrefab { get; set; }
	[Property] public GameObject CatViewPrefab { get; set; }
	[Property] public string CatAttachSoundPath { get; set; }
	[Property] public int CatCapacity { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( OnCatChanged ) )] public int CatShotsLeft { get; protected set; }
	public bool CatAttached => CatShotsLeft > 0;
	protected virtual bool CanAttachCat => true;

	protected override void OnControl()
	{
		if ( CatViewPrefab.IsValid() && Input.Down( "use" ) && Input.Pressed( "reload" ) )
		{
			if ( NextPrimaryFire <= 0 && !IsReloading ) AttachCat();
			return;
		}
		base.OnControl();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	private void AttachCat()
	{
		if ( !CanAttachCat || CatAttached || !CatViewPrefab.IsValid() || !IsActive || IsReloading || !base.HasPrimaryAmmo() ) return;
		if ( CatCapacity <= 0 || !CatPickup.TakeOne( Inventory ) ) return;
		CatShotsLeft = CatCapacity;
		PlayCatSound();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	protected void PlayCatSound() => PlayHolderSound( CatAttachSoundPath );

	protected virtual void OnCatChanged( int previous, int current )
	{
		if ( (previous > 0) == (current > 0) ) return;
		UpdateWorldCat();
		if ( !ViewModel.IsValid() ) return;
		DestroyViewModel();
		CreateViewModel();
	}

	protected override bool OnDrop()
	{
		if ( !base.OnDrop() ) return false;
		if ( CatAttached && CatPickupPrefab.IsValid() )
		{
			CatShotsLeft = 0;
			var pickup = CatPickupPrefab.Clone( WorldPosition, WorldRotation );
			if ( pickup.GetComponent<Rigidbody>() is { } body && GetComponent<Rigidbody>() is { } weaponBody )
				body.Velocity = weaponBody.Velocity;
			pickup.NetworkSpawn();
		}
		return true;
	}

	protected override void CreateWorldModel()
	{
		base.CreateWorldModel();
		UpdateWorldCat();
	}

	void UpdateWorldCat()
	{
		if ( WorldModel.IsValid() && WorldModel.GetComponent<FirearmWorld>()?.Cat is { } cat && cat.IsValid() )
			cat.GameObject.Enabled = CatAttached;
	}

	protected override void CreateViewModel()
	{
		if ( !CatAttached ) { base.CreateViewModel(); return; }
		var normal = ViewModelPrefab;
		try
		{
			ViewModelPrefab = CatViewPrefab;
			base.CreateViewModel();
		}
		finally
		{
			ViewModelPrefab = normal;
		}
	}
}
