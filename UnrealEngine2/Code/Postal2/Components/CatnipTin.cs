using Sandbox;
using UnrealEngine2.Postal2.Npcs;

namespace UnrealEngine2.Postal2;

public sealed class CatnipTin : Component, Component.ICollisionListener
{
	[Property] public Model Dish { get; set; }
	[Property] public Model Lid { get; set; }
	[Property] public GameObject Puff { get; set; }
	[Property] public float NoticeRadius { get; set; }
	[Property] public int NoticeInterval { get; set; }
	[Property] public float LidSpeed { get; set; }
	[Property] public float LidLift { get; set; }
	[Property] public float LidSpin { get; set; }
	TimeUntil nextNotice;
	[Sync( SyncFlags.FromHost ), Change( nameof( OnOpenedChanged ) )] bool Opened { get; set; }
	bool landed;
	GameObject vapor;

	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( Networking.IsHost && !landed && PowerupPickup.IsLanding( collision ) ) landed = true;
	}

	protected override void OnUpdate()
	{
		if ( Opened || !Networking.IsHost || nextNotice > 0 || !landed ) return;
		nextNotice = NoticeInterval;
		foreach ( var obj in Scene.FindInPhysics( new Sphere( WorldPosition, NoticeRadius ) ) )
			if ( obj.GetComponent<MountedPawn>() is { } pawn && pawn.Cat.IsValid() )
				pawn.NoticeCatnip( this );
	}

	protected override void OnStart() => ApplyOpenState();
	void OnOpenedChanged( bool before, bool after ) => ApplyOpenState();

	void ApplyOpenState()
	{
		if ( !Opened ) return;
		GetComponent<Rigidbody>( true ).Enabled = false;
		GetComponent<BoxCollider>( true ).Enabled = false;
		GetComponent<ModelRenderer>().Model = Dish;
		if ( !Application.IsDedicatedServer && Puff.IsValid() && !vapor.IsValid() ) vapor = Puff.Clone( global::Transform.Zero, GameObject );
	}

	internal void Open()
	{
		if ( Opened ) return;
		Opened = true;

		var lid = new GameObject( true, "Catnip tin lid" ) { WorldTransform = WorldTransform };
		lid.AddComponent<ModelRenderer>().Model = Lid;
		var collider = lid.AddComponent<BoxCollider>();
		collider.Center = Lid.Bounds.Center;
		collider.Scale = Lid.Bounds.Size;
		var velocity = Vector3.Random.Normal * LidSpeed;
		var body = lid.AddComponent<Rigidbody>();
		body.AngularVelocity = new( Game.Random.Float( LidSpin ), Game.Random.Float( LidSpin ), LidSpin );
		body.Velocity = velocity.WithZ( System.MathF.Abs( velocity.z ) + LidLift );
		lid.NetworkSpawn();
	}
}
