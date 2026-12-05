using GoldSrc.Maps;

namespace GoldSrc.CryOfFear;

[Hide]
public sealed class ValvePickup : BaseInventoryItem
{
	internal const string ItemFile = "inventoryitems/valve.txt";
	internal const string ItemModel = "models/items/valve.mdl";

	[Property, Hide] public bool Collected { get; set; }

	public override bool ShouldAvoid => true;
	protected override bool OnCanSwitchTo() => false;

	internal static GameObject Create( Transform transform, Model model )
	{
		var go = new GameObject( false, "Valve" ) { WorldTransform = transform, NetworkMode = NetworkMode.Object };
		go.Tags.Add( "removable", "nocollide_props" );
		go.AddComponent<ModelRenderer>().Model = model;
		var collider = go.AddComponent<BoxCollider>();
		collider.Center = model.Bounds.Center;
		collider.Scale = model.Bounds.Size;
		go.AddComponent<Rigidbody>();
		go.AddComponent<ValvePickup>().DisplayName = go.Name;
		return go;
	}

	internal static void Drop( Vector3 position, Rotation rotation, Vector3 velocity )
	{
		var model = Model.Load( $"mount://cof/cryoffear/{ItemModel}.vmdl" );
		if ( model is not { IsError: false } || !model.IsValid() ) return;
		var go = Create( new Transform( position, rotation ), model );
		go.Enabled = true;
		go.GetComponent<Rigidbody>().Velocity = velocity;
		if ( Networking.IsActive ) go.NetworkSpawn();
	}

	protected override void OnAdded( BaseInventoryComponent inventory )
	{
		base.OnAdded( inventory );
		if ( Collected ) return;
		Collected = true;

		if ( Sandbox.Mounting.Directory.Get( "cof" ) is CryOfFearMount mount )
			mount.NpcAudio.Emit( "buttons/lighterpickup.wav", inventory.WorldPosition, attenuation: 0.8f );
		GetComponent<Relay>( true )?.Trigger( inventory.GameObject );
	}
}
