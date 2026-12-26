namespace Respawn.R5;

/// <summary>Creates the mounted weapon prefab so the normal pickup and inventory handlers own it.</summary>
public sealed class ApexWeaponSpawn : Component
{
	[Property] public string WeaponName { get; set; }
	[Property] public bool Refill { get; set; }

	private Weapon _weapon;
	private TimeUntil _nextCheck;

	protected override void OnStart() => Spawn();

	protected override void OnUpdate()
	{
		if ( !Refill || !Networking.IsHost || !_nextCheck ) return;
		_nextCheck = 2f;
		if ( _weapon.IsValid() && !_weapon.HasOwner ) return;
		if ( _weapon.IsValid() && _weapon.GetComponent<Rigidbody>() is { } body ) body.MotionEnabled = true;
		Spawn();
	}

	private void Spawn()
	{
		if ( !Networking.IsHost || string.IsNullOrEmpty( WeaponName ) ) return;
		var prefab = GameObject.GetPrefab( $"mount://r5/entities/weapons/{WeaponName}.prefab" );
		if ( !prefab.IsValid() ) return;
		var item = prefab.Clone( new CloneConfig { Transform = WorldTransform, StartEnabled = true } );
		_weapon = item.GetComponent<Weapon>();
		if ( Refill && item.GetComponent<Rigidbody>() is { } body ) body.MotionEnabled = false;
		item.NetworkSpawn();
		_nextCheck = 2f;
		if ( !Refill ) GameObject.Destroy();
	}
}
