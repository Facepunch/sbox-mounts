using GoldSrc.HalfLife;
using GoldSrc.Maps;

namespace GoldSrc.CrackLifeAnniversary;

internal enum PhoneSupport { Ammo, Health, Airstrike }

[Hide]
public sealed class PhoneDelivery : Component
{
	const string MountId = "clanniversary";
	static readonly (string Model, string Ammo, int Amount)[] Supply =
	[
		("w_shotbox", "buckshot", 12),
		("w_crossbow_clip", "bolts", 5),
		("w_357ammobox", "357", 6),
		("w_9mmARclip", "9mm", 50)
	];

	GameObject _caller;
	PhoneSupport _service;
	TimeUntil _action;
	bool _incoming;

	internal static void Schedule( GameObject caller, Vector3 position, PhoneSupport service )
	{
		var go = new GameObject( true, "Phone delivery" ) { NetworkMode = NetworkMode.Never, WorldPosition = position };
		var delivery = go.AddComponent<PhoneDelivery>();
		delivery._caller = caller;
		delivery._service = service;
		delivery._action = 12;
		ShowMarker( position );
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost || _action > 0 ||
			Sandbox.Mounting.Directory.Get( MountId ) is not GameMount mount ) return;

		if ( !_incoming )
		{
			mount.NpcAudio.Emit( "weapons/mortar.wav", WorldPosition );
			_incoming = true;
			_action = 3;
			return;
		}

		if ( _service == PhoneSupport.Airstrike )
		{
			Blast.DamageInRadius( GameObject, _caller, WorldPosition, 200, 500, "blast" );
			ScreenEffects.Shake( Scene, WorldPosition, 25, 150, 1, 1500 );
			mount.NpcAudio.Emit( "weapons/mortarhit.wav", WorldPosition, pitch: Game.Random.Int( 95, 124 ) / 100f );
		}
		else
		{
			mount.NpcAudio.Emit( "items/suitchargeok1.wav", WorldPosition, pitch: 1.5f );
			if ( _service == PhoneSupport.Health ) SpawnHealth( mount );
			else SpawnAmmo( mount );
		}
		ShowDelivery( WorldPosition, _service == PhoneSupport.Airstrike );
		GameObject.Destroy();
	}

	void SpawnAmmo( GameMount mount )
	{
		foreach ( var (name, ammo, amount) in Supply )
		{
			var path = mount.FindMountPath( $"models/{name}.mdl" );
			if ( path is null || Model.Load( $"mount://{mount.Ident}/{path}.vmdl" ) is not { IsError: false } model ) continue;
			var ammoPath = $"ammo/{ammo}.ammo";
			var source = mount.GetByPath( $"mount://{mount.Ident}/{ammoPath}" ) is null ? "hl1" : mount.Ident;
			var resource = GameResource.Load<BaseAmmoResource>( $"mount://{source}/{ammoPath}" );
			if ( resource is null ) continue;
			var pickup = AmmoPickup.Create( new Transform( WorldPosition ), model, resource, amount, ammo );
			pickup.GetComponent<AmmoPickup>().SoundMount = mount.Ident;
			pickup.NetworkSpawn( true, null );
		}
	}

	void SpawnHealth( GameMount mount )
	{
		var path = mount.FindMountPath( "models/w_medkit.mdl" );
		if ( path is null || Model.Load( $"mount://{mount.Ident}/{path}.vmdl" ) is not { IsError: false } model ) return;
		for ( int i = 0; i < 4; ++i )
		{
			var go = new GameObject( false, "Health Kit" ) { WorldPosition = WorldPosition };
			go.AddComponent<ModelRenderer>().Model = model;
			var trigger = go.AddComponent<BoxCollider>();
			trigger.Center = Vector3.Up * 8;
			trigger.Scale = new Vector3( 32, 32, 16 );
			trigger.IsTrigger = true;
			go.AddComponent<SuitItem>().Item = "item_healthkit";
			go.Enabled = true;
			go.NetworkSpawn( true, null );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShowMarker( Vector3 position )
	{
		if ( Application.IsDedicatedServer ) return;
		var go = new GameObject( false, "Phone coordinates" ) { NetworkMode = NetworkMode.Never, WorldPosition = position + Vector3.Up };
		var light = go.AddComponent<PointLight>();
		light.LightColor = new Color32( 255, 34, 34, 255 );
		light.Radius = 150;
		light.Shadows = false;
		go.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 15;
		go.Enabled = true;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShowDelivery( Vector3 position, bool airstrike )
	{
		if ( Application.IsDedicatedServer || Sandbox.Mounting.Directory.Get( MountId ) is not GameMount mount ) return;
		EnergyBeam.Show( position, position + Vector3.Up * 1024, airstrike ? Color.White : new Color32( 0, 128, 255, 255 ),
			"lgtning", "Phone delivery beam", 10, 1.5f, mount );
		if ( airstrike ) ImpactDecal.Place( position, Vector3.Up, $"scorch{Game.Random.Int( 1, 2 )}", 48, mount );
	}
}
