namespace Quake.Mods.MachineGames;

public sealed partial class Horde
{
	public readonly record struct KeyStart( Vector3 Position, int Flags );
	[Property] public KeyStart[] KeyStarts { get; set; }
	[Property] public Model SilverModel { get; set; }
	[Property] public Model GoldModel { get; set; }
	[Property] public SoundEvent KeySound { get; set; }
	[Sync( SyncFlags.FromHost )] public int SilverKeys { get; private set; }
	[Sync( SyncFlags.FromHost )] public int GoldKeys { get; private set; }

	private void SpawnKey()
	{
		if ( KeyStarts is not { Length: > 0 } ) return;
		var flag = Wave switch { 3 => 1, 6 => 2, 9 => 4, _ => 8 };
		var marker = KeyStarts.FirstOrDefault( x => (x.Flags & flag) != 0, KeyStarts[0] );
		bool gold = Wave == 9;
		var model = gold ? GoldModel : SilverModel;
		if ( model is not { IsError: false } ) return;
		var item = new GameObject( true, gold ? "Gold key" : "Silver key" ) { WorldPosition = marker.Position + Vector3.Up * 32 };
		item.AddComponent<ModelRenderer>().Model = model;
		var contact = new GameObject( item, true, "Floor contact" );
		contact.Tags.Add( "nocollide_props" );
		var solid = contact.AddComponent<BoxCollider>();
		solid.Center = model.Bounds.Center;
		solid.Scale = model.Bounds.Size;
		var trigger = item.AddComponent<BoxCollider>();
		trigger.IsTrigger = true;
		trigger.Center = Vector3.Up * 3.5f;
		trigger.Scale = new Vector3( 32, 32, 57 );
		var pickup = item.AddComponent<MapKey>();
		pickup.Color = gold ? KeyRing.KeyColor.Gold : KeyRing.KeyColor.Silver;
		pickup.PickupSound = KeySound;
		pickup.Horde = this;
		var body = item.AddComponent<Rigidbody>();
		body.Locking = new PhysicsLock { Pitch = true, Yaw = true, Roll = true };
		body.Velocity = Vector3.Up * 255;
		if ( Networking.IsActive ) item.NetworkSpawn();
		ShowSpawn( item.WorldPosition );
	}

	internal void CollectKey( KeyRing.KeyColor color )
	{
		if ( color == KeyRing.KeyColor.Silver ) SilverKeys++;
		else GoldKeys++;
		if ( stage == Stage.Prepare ) next = 0;
	}

	internal bool SpendKeys( KeyRing.KeyColor colors )
	{
		bool silver = colors.HasFlag( KeyRing.KeyColor.Silver ), gold = colors.HasFlag( KeyRing.KeyColor.Gold );
		if ( silver && SilverKeys <= 0 || gold && GoldKeys <= 0 ) return false;
		if ( silver ) SilverKeys--;
		if ( gold ) GoldKeys--;
		return true;
	}
}
