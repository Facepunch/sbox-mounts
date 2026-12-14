using Door = Sandbox.Mapping.Door;

namespace Quake.Mods.Copper;

[Hide]
public sealed class DoorLock : Component
{
	[Property] public Door Door { get; set; }
	[Property] public DoorLock[] Leaves { get; set; }
	[Property] public bool Toggle { get; set; }
	public bool Locked { get; private set; }
	private bool previousLock;

	public void Activate( GameObject user )
	{
		if ( !Networking.IsHost || Locked || !Door.IsValid() ) return;
		if ( Toggle ) Door.Toggle( user );
		else Door.Open( user );
	}

	public void SetLocked( bool locked )
	{
		if ( !Networking.IsHost || Locked == locked ) return;
		foreach ( var leaf in Leaves )
		{
			if ( !leaf.IsValid() || !leaf.Door.IsValid() ) continue;
			if ( locked ) leaf.previousLock = leaf.Door.IsLocked;
			leaf.Locked = locked;
			leaf.Door.IsLocked = locked || leaf.previousLock;
			if ( !locked ) leaf.GetComponent<ShootableDoor>()?.ResetDamage();
		}
		if ( locked && Door.IsValid() && !Toggle && Door.AutoCloseDelay != -1 ) Door.Close();
	}
}
