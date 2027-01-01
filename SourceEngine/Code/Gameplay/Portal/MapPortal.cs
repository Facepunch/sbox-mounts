using System;

namespace Source1.Portals;

[Hide]
public sealed class MapPortal : Component, IMapInput, IMapOutputs
{
	[Property] public int LinkageGroup { get; set; }
	[Property] public bool Orange { get; set; }
	[Property, Sync( SyncFlags.FromHost ), Change( nameof( OnOpenChanged ) )] public bool Open { get; set; }
	[Property] public Doo OnPlacedSuccessfully { get; set; }
	PortalSurface _surface;
	internal PortalGun Gun { get; set; }

	void IMapOutputs.Wire( Func<string, bool, Doo> output ) => OnPlacedSuccessfully = output( "OnPlacedSuccessfully", true );

	internal void Placed( GameObject user ) => RunDoo( OnPlacedSuccessfully, c => c.SetArgument( "user", user ) );

	Doo.Block IMapInput.BuildInput( string input, string parameter, bool hasUser ) => input.ToLowerInvariant() switch
	{
		"setactivatedstate" => this.Call( nameof( SetOpen ), new Doo.LiteralExpression { LiteralValue = parameter == "1" } ),
		"fizzle" => this.Call( nameof( SetOpen ), new Doo.LiteralExpression { LiteralValue = false } ),
		_ => null
	};

	public void SetOpen( bool open )
	{
		if ( !Networking.IsHost ) return;
		if ( Gun.IsValid() ) Gun.FizzlePortal( Orange );
		Open = open;
	}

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
			go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			_surface = go.AddComponent<PortalSurface>();
			_surface.IsSecondary = Orange;
			_surface.Fizzle = () => SetOpen( false );
			_surface.LinkageGroup = LinkageGroup;
		}
		_surface.WorldTransform = ResolveSurface();
		_surface.GameObject.Enabled = true;
		LinkPartner( _surface );
		PortalVolume.OnPortalPlaced( _surface );
		if ( Networking.IsHost ) Placed( GameObject );
	}

	// Fixed portals use the supporting brush normal when activated. Some BSP
	// anchors lie exactly on the wall with their authored forward tangent to it.
	Transform ResolveSurface()
	{
		var origin = WorldPosition;
		var basis = WorldRotation;
		ReadOnlySpan<Vector3> directions = [basis.Forward, basis.Left, basis.Right, basis.Up, basis.Down];
		foreach ( var direction in directions )
		{
			var depth = direction == basis.Forward ? 8 : 1;
			var hit = Scene.Trace.Ray( origin + direction, origin - direction * depth )
				.WithTag( "world" ).WithoutTags( PortalWorldGeometry.ExcludedTags ).Run();
			if ( !hit.Hit || hit.StartedSolid || hit.Normal.Dot( direction ) <= 0 ) continue;
			var up = MathF.Abs( hit.Normal.Dot( basis.Up ) ) > 0.99f ? basis.Forward : basis.Up;
			return new Transform( hit.HitPosition, Rotation.LookAt( hit.Normal, up ) );
		}
		return WorldTransform;
	}

	internal static void LinkPartner( PortalSurface surface )
	{
		foreach ( var other in surface.Scene.GetAllComponents<PortalSurface>() )
		{
			if ( other.Size != surface.Size || other.IsSecondary == surface.IsSecondary || other.LinkageGroup != surface.LinkageGroup || !other.Active || other.Linked.IsValid() ) continue;
			surface.Link( other );
			return;
		}
	}
}

[Hide]
public sealed class PortalGunPickup : Component, Component.ITriggerListener, IMapOutputs, IMapInput
{
	[Property] public string Prefab { get; set; }
	[Property] public PortalGun Gun { get; set; }
	[Property] public Doo OnPlayerPickup { get; set; }

	void IMapOutputs.Wire( Func<string, bool, Doo> output ) => OnPlayerPickup = output( "OnPlayerPickup", true );

	Doo.Block IMapInput.BuildInput( string input, string parameter, bool hasUser ) => input.ToLowerInvariant() switch
	{
		"chargeportal1" => this.Call( nameof( Charge ), new Doo.LiteralExpression { LiteralValue = false } ),
		"chargeportal2" => this.Call( nameof( Charge ), new Doo.LiteralExpression { LiteralValue = true } ),
		"fireportal1" => this.Call( nameof( Fire ), new Doo.LiteralExpression { LiteralValue = false } ),
		"fireportal2" => this.Call( nameof( Fire ), new Doo.LiteralExpression { LiteralValue = true } ),
		_ => null
	};

	// Hammer can address the gun's portals by the name of the prop_portal
	// of that colour. The opposite colour can have several fixed placements.
	protected override void OnStart()
	{
		if ( !Networking.IsHost || !Gun.IsValid() ) return;
		foreach ( var portal in Scene.GetAllComponents<MapPortal>() )
		{
			if ( portal.LinkageGroup != 0 || portal.Gun.IsValid() ) continue;
			if ( portal.Orange ? Gun.CanFireOrange : Gun.CanFireBlue ) portal.Gun = Gun;
		}
	}

	Transform Muzzle => GetComponent<SkinnedModelRenderer>()?.GetAttachment( "muzzle" ) ?? WorldTransform;

	[Rpc.Broadcast( NetFlags.HostOnly )]
	public void Charge( bool orange )
	{
		if ( !Application.IsDedicatedServer )
			MountedEffects.Spawn( orange ? "portal_2_charge" : "portal_1_charge", Muzzle, "portal" );
	}

	public void Fire( bool orange )
	{
		if ( !Networking.IsHost || !Gun.IsValid() ) return;
		var muzzle = Muzzle;
		Gun.Shoot( orange, new Ray( muzzle.Position, muzzle.Forward ) );
	}

	void ITriggerListener.OnTriggerEnter( Collider self, Collider other )
	{
		if ( !Networking.IsHost || other.GetComponentInParent<BaseInventoryComponent>() is not { } inventory ) return;
		var gun = inventory.GetItem<PortalGun>();
		if ( gun is null )
		{
			if ( inventory.Pickup( Prefab ) is not PortalGun item ) return;
			gun = item;
			gun.CanFireBlue = Gun.CanFireBlue;
			gun.CanFireOrange = Gun.CanFireOrange;
		}
		else
		{
			gun.CanFireBlue |= Gun.CanFireBlue;
			gun.CanFireOrange |= Gun.CanFireOrange;
		}
		gun.InheritPortals( Gun );
		foreach ( var portal in Scene.GetAllComponents<MapPortal>() )
			if ( portal.Gun == Gun ) portal.Gun = gun;
		inventory.Switch( gun );
		RunDoo( OnPlayerPickup, c => c.SetArgument( "user", inventory.GameObject ) );
		GameObject.Destroy();
	}
}
