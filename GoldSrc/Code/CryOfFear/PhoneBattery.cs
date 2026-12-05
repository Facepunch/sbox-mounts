using GoldSrc.Maps;

namespace GoldSrc.CryOfFear;

[Hide]
public sealed class PhoneBattery : BaseInventoryItem
{
	[Property, Hide] public bool Collected { get; set; }

	public override bool ShouldAvoid => true;
	protected override bool OnCanSwitchTo() => false;

	internal static GameObject Create( Transform transform, Model model )
	{
		var go = new GameObject( false, "Mobile Phone Battery" ) { WorldTransform = transform };
		go.Tags.Add( "removable", "nocollide_props" );
		go.AddComponent<ModelRenderer>().Model = model;
		var collider = go.AddComponent<BoxCollider>();
		collider.Center = model.Bounds.Center;
		collider.Scale = model.Bounds.Size;
		go.AddComponent<Rigidbody>();
		var battery = go.AddComponent<PhoneBattery>();
		battery.DisplayName = go.Name;
		return go;
	}

	protected override void OnAdded( BaseInventoryComponent inventory )
	{
		base.OnAdded( inventory );
		if ( Collected ) return;
		Collected = true;

		if ( Sandbox.Mounting.Directory.Get( "cof" ) is CryOfFearMount mount )
			mount.NpcAudio.Emit( "buttons/button5.wav", inventory.WorldPosition, attenuation: 0.8f );
		GetComponent<Relay>( true )?.Trigger( inventory.GameObject );
	}
}
