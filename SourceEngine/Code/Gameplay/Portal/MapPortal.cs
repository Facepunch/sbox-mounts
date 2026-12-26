using System;

namespace Source1.Portals;

[Hide]
public sealed class MapPortal : Component, IMapInput
{
	[Property] public string MountName { get; set; }
	[Property] public bool Orange { get; set; }
	[Property, Sync( SyncFlags.FromHost ), Change( nameof( OnOpenChanged ) )] public bool Open { get; set; }
	PortalSurface _surface;

	Doo.Block IMapInput.BuildInput( string input, string parameter, bool hasUser ) => input.ToLowerInvariant() switch
	{
		"setactivatedstate" => this.Call( nameof( SetOpen ), new Doo.LiteralExpression { LiteralValue = parameter == "1" } ),
		"fizzle" => this.Call( nameof( SetOpen ), new Doo.LiteralExpression { LiteralValue = false } ),
		_ => null
	};

	public void SetOpen( bool open ) => Open = open;

	protected override void OnStart() => OnOpenChanged( false, Open );

	void OnOpenChanged( bool previous, bool open )
	{
		if ( !Active ) return;
		if ( !open )
		{
			if ( _surface.IsValid() ) _surface.GameObject.Enabled = false;
			return;
		}

		if ( !_surface.IsValid() )
		{
			var go = new GameObject( GameObject, false, "Map portal" );
			go.LocalTransform = global::Transform.Zero;
			go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			_surface = go.AddComponent<PortalSurface>();
			_surface.IsSecondary = Orange;
			_surface.MountName = MountName;
		}
		_surface.GameObject.Enabled = true;
		LinkPartner( _surface );
	}

	internal static void LinkPartner( PortalSurface surface )
	{
		foreach ( var other in surface.Scene.GetAllComponents<MapPortal>() )
		{
			if ( other.Orange == surface.IsSecondary || !other._surface.IsValid() || !other._surface.Active ) continue;
			surface.Link( other._surface );
			return;
		}
	}
}

[Hide]
public sealed class PortalGunPickup : Component, Component.ITriggerListener, IMapOutputs
{
	[Property] public string Prefab { get; set; }
	[Property] public bool Blue { get; set; }
	[Property] public bool Orange { get; set; }
	[Property] public Doo OnPlayerPickup { get; set; }

	void IMapOutputs.Wire( Func<string, bool, Doo> output ) => OnPlayerPickup = output( "OnPlayerPickup", true );

	void ITriggerListener.OnTriggerEnter( Collider self, Collider other )
	{
		if ( !Networking.IsHost || other.GetComponentInParent<BaseInventoryComponent>() is not { } inventory ) return;
		var gun = inventory.GetItem<PortalGun>();
		if ( gun is null )
		{
			if ( inventory.Pickup( Prefab ) is not PortalGun item ) return;
			gun = item;
			gun.CanFireBlue = Blue;
			gun.CanFireOrange = Orange;
		}
		else
		{
			gun.CanFireBlue |= Blue;
			gun.CanFireOrange |= Orange;
		}
		inventory.Switch( gun );
		RunDoo( OnPlayerPickup, c => c.SetArgument( "user", inventory.GameObject ) );
		GameObject.Destroy();
	}
}
