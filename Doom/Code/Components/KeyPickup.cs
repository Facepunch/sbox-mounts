namespace Doom;

public sealed class KeyPickup : Component, Component.ITriggerListener
{
	[Property] public Keys Item { get; set; }
	[Property] public SoundEvent PickupSound { get; set; }

	void ITriggerListener.OnTriggerEnter( Collider other )
	{
		if ( !Networking.IsHost || !other.IsValid() || GameObject.IsDestroyed ) return;
		var player = other.GetComponentInParent<PlayerController>();
		if ( !player.IsValid() || Item == Keys.None ) return;
		var ring = player.GetComponent<KeyRing>();
		bool created = !ring.IsValid();
		if ( created ) ring = player.AddComponent<KeyRing>();
		if ( !ring.Collect( Item ) ) return;
		if ( created && player.Network.Active ) player.Network.Refresh( ring );

		if ( PickupSound is not null ) MapAudio.Play( PickupSound, WorldPosition, player );
		if ( !Networking.IsActive ) GameObject.Destroy();
	}
}

public sealed class KeyRing : Component
{
	[Sync( SyncFlags.FromHost )] private int Bits { get; set; }
	public Keys Held => (Keys)Bits;

	internal bool Opens( int special, Keys allowed )
	{
		if ( !LineSpecials.IsLockedDoor( special ) ) return (Held & allowed) != 0;

		int key = (special >> 6) & 7;
		bool sameColor = (special & 512) != 0;
		if ( key == 0 ) return Held != Keys.None;
		if ( key == 7 )
			return sameColor ? (Held & Keys.Red) != 0 && (Held & Keys.Blue) != 0 && (Held & Keys.Yellow) != 0 : Held == Keys.All;

		int bit = 1 << (key - 1);
		if ( sameColor ) bit |= key <= 3 ? bit << 3 : bit >> 3;
		return (Held & (Keys)bit) != 0;
	}

	internal bool Collect( Keys item )
	{
		if ( item == Keys.None || (Held & item) == item ) return false;
		Bits |= (int)item;
		return true;
	}
}
