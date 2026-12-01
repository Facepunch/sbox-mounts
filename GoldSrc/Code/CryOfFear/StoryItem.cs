using System;
using System.Text.RegularExpressions;
using GoldSrc.Maps;

namespace GoldSrc.CryOfFear;

[Hide]
public sealed class StoryItem : BaseCombatWeapon
{
	const float UseReach = 80;
	const float NearbyReach = 64;
	const string PickupSample = "weapons/item_get.wav";
	static readonly Regex ItemField = new( @"""([^""]+)""\s*\{\s*data\s+""([^""]*)""\s*\}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant );

	[Property] public string Key { get; set; }
	[Property] public bool Droppable { get; set; }
	[Property] public string PickupSound { get; set; }
	[Property, Hide] public bool Collected { get; set; }
	public override bool ShouldAvoid => true;

	internal sealed record Definition( string Key, string Name, string Model, string Icon, string Sound, bool Droppable )
	{
		internal static Definition Read( CryOfFearMount mount, string path )
		{
			if ( string.IsNullOrEmpty( path ) || !path.StartsWith( "inventoryitems/", StringComparison.OrdinalIgnoreCase ) ||
				mount.FindFile( path ) is not { } file ) return null;

			var fields = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
			foreach ( Match field in ItemField.Matches( mount.FileSystem.ReadAllText( file ) ) )
				fields.TryAdd( field.Groups[1].Value, field.Groups[2].Value );
			var key = fields.GetValueOrDefault( "map_name" );
			if ( string.IsNullOrEmpty( key ) || fields.GetValueOrDefault( "classname" ) != "item_key" ) return null;
			return new( key, fields.GetValueOrDefault( "nice_name" ) ?? key, fields.GetValueOrDefault( "3dmdl" ),
				CampaignArt.TexturePath( mount, fields.GetValueOrDefault( "inventory_picture" ) ),
				fields.GetValueOrDefault( "pickup_sound" ) ?? PickupSample, fields.GetValueOrDefault( "droppable" ) == "1" );
		}
	}

	internal static StoryItem Create( Transform transform, Definition definition, Model model, string sample = null )
	{
		var go = new GameObject( false, definition.Name ) { WorldTransform = transform, NetworkMode = NetworkMode.Object };
		go.Tags.Add( "removable", "nocollide_props" );
		go.AddComponent<ModelRenderer>().Model = model;
		var collider = go.AddComponent<BoxCollider>();
		collider.Center = model.Bounds.Center;
		collider.Scale = model.Bounds.Size;
		go.AddComponent<Rigidbody>();
		var item = go.AddComponent<StoryItem>();
		item.Key = definition.Key;
		item.DisplayName = definition.Name;
		item.DisplayIcon = definition.Icon is { } icon ? Texture.Load( icon ) : null;
		item.PickupSound = sample ?? definition.Sound;
		item.Droppable = definition.Droppable;
		return item;
	}

	protected override void OnAdded( BaseInventoryComponent inventory )
	{
		base.OnAdded( inventory );
		if ( Collected ) return;
		Collected = true;
		PlaySample( PickupSound, inventory.WorldPosition );
		GetComponent<Relay>( true )?.Trigger( inventory.GameObject );
	}

	internal static bool HasItem( BaseInventoryComponent inventory, string key ) =>
		inventory.Items.OfType<StoryItem>().Any( item => item.Key == key );

	protected override bool OnAdding( BaseInventoryComponent inventory ) => !HasItem( inventory, Key );

	protected override void OnEquipped()
	{
		GetComponent<ModelRenderer>( true ).Enabled = false;
		base.OnEquipped();
	}

	protected override bool OnDrop()
	{
		if ( !Droppable ) return false;
		GetComponent<ModelRenderer>( true ).Enabled = true;
		return base.OnDrop();
	}

	protected override void OnControl()
	{
		if ( Input.Pressed( "attack1" ) ) UseItem();
	}

	[Rpc.Host]
	void UseItem()
	{
		var player = Inventory?.GetComponentInParent<PlayerController>();
		if ( !IsActive || !player.IsValid() || MapState.PlayerVitals( player ) is not { Health: > 0 } ||
			(Rpc.Caller is not null && (player.Network.Owner ?? Connection.Local) != Rpc.Caller) ) return;

		var ray = player.EyeTransform.ForwardRay;
		var hit = Scene.Trace.Ray( ray.Position, ray.Position + ray.Forward * UseReach )
			.IgnoreGameObjectHierarchy( player.GameObject ).WithoutTags( "trigger" ).Run();
		var used = TryUse( hit.GameObject, player );
		if ( !used )
		{
			var nearby = Scene.GetAllComponents<InterDoor>().Where( door => door.RequiredItem == Key && door.Locked ).Select( door => door.GameObject )
				.Concat( Scene.GetAllComponents<BrushLock>().Where( brush => brush.RequiredItem == Key && brush.Locked ).Select( brush => brush.GameObject ) )
				.Where( target => target.WorldPosition.DistanceSquared( player.WorldPosition ) <= NearbyReach * NearbyReach )
				.OrderBy( target => target.WorldPosition.DistanceSquared( player.WorldPosition ) );
			used = nearby.Any( target => TryUse( target, player ) );
		}
		PlaySample( used ? "inventory/inventory_click.wav" : "inventory/inventory_no.wav", player.WorldPosition );
	}

	bool TryUse( GameObject target, PlayerController player )
	{
		if ( !target.IsValid() ) return false;
		if ( target.GetComponentInParent<InterDoor>() is { } door ) return door.ApplyItem( this, player );
		return target.GetComponentInParent<BrushLock>()?.ApplyItem( this, player ) == true;
	}

	internal bool Spend( string required, bool keep )
	{
		if ( string.IsNullOrEmpty( required ) || Key != required || Inventory is not { } inventory ) return false;
		if ( keep ) return true;
		inventory.Remove( this );
		return !IsValid || GameObject.IsDestroyed || Inventory != inventory;
	}

	static void PlaySample( string sample, Vector3 position )
	{
		if ( Sandbox.Mounting.Directory.Get( "cof" ) is CryOfFearMount mount )
			mount.NpcAudio.Emit( sample, position, attenuation: 0.8f );
	}
}
