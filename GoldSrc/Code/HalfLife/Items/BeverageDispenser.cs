using GoldSrc.Maps;

namespace GoldSrc.HalfLife;

public sealed class BeverageDispenser : MapEntity
{
	[Property] public Model CanModel { get; set; }
	[Property] public float Stock { get; set; } = 10;
	[Property] public int Skin { get; set; }
	SodaCan _waiting;

	public override void Trigger( GameObject activator = null )
	{
		if ( !CanTrigger || !Networking.IsHost || Stock <= 0 || _waiting.IsValid() || !CanModel.IsValid() ) return;
		var go = new GameObject( false, "item_sodacan" ) { WorldTransform = WorldTransform };
		_waiting = SodaCan.Create( go, CanModel, Skin == 6 ? Game.Random.Int( 0, 5 ) : Skin );
		Stock--;
		go.Enabled = true;
		go.NetworkSpawn( true, null );
	}

	public override void TurnOff( GameObject activator = null ) => Trigger( activator );
}

public sealed class SodaCan : MapEntity, Component.ITriggerListener
{
	[Property] public BoxCollider Pickup { get; set; }
	TimeUntil _ready;

	internal static SodaCan Create( GameObject go, Model model, int skin )
	{
		var renderer = go.AddComponent<ModelRenderer>();
		renderer.Model = model;
		if ( skin > 0 ) renderer.MaterialGroup = $"Skin {skin}";
		go.AddComponent<SphereCollider>().Radius = 1;
		var body = go.AddComponent<Rigidbody>();
		body.EnableImpactDamage = false;
		body.RigidbodyFlags |= RigidbodyFlags.DisableCollisionSounds;
		var pickup = go.AddComponent<BoxCollider>( false );
		pickup.IsTrigger = true;
		pickup.Center = Vector3.Up * 4;
		pickup.Scale = new Vector3( 16, 16, 8 );
		var can = go.AddComponent<SodaCan>();
		can.Pickup = pickup;
		return can;
	}

	protected override void OnStart() => _ready = 0.5f;

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !Pickup.IsValid() || Pickup.Enabled || _ready > 0 ) return;
		Pickup.Enabled = true;
		if ( Sandbox.Mounting.Directory.Get( "hl1" ) is HalfLifeMount mount )
			mount.NpcAudio.Emit( "weapons/g_bounce3.wav", WorldPosition );
	}

	void ITriggerListener.OnTriggerEnter( Collider other )
	{
		if ( !Networking.IsHost || !CanTrigger || !Pickup.IsValid() || !Pickup.Enabled ) return;
		var player = other.GetComponentInParent<PlayerController>();
		if ( !player.IsValid() ) return;
		if ( MapState.PlayerVitals( player ) is { Health: > 0 } vitals && vitals.Health < vitals.MaxHealth )
			vitals.Health = System.Math.Min( vitals.Health + 1, vitals.MaxHealth );
		Kill();
	}
}
