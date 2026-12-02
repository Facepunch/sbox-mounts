namespace Source1.JabroniBrawl;

public sealed class CardboardDecoy : Component, Component.IDamageable
{
	[Property] public GameObject Original { get; set; }
	[Property] public float RunSpeed { get; set; }
	[Property] public bool Duck { get; set; }
	[Property] public Vector3 HullSize { get; set; }
	[Property] public SkinnedModelRenderer Appearance { get; set; }
	[Sync( SyncFlags.FromHost )] bool Moving { get; set; } = true;

	TimeUntil? _removeAt;
	GameObject _boxModel;

	internal static void Spawn( PlayerController player, SkinnedModelRenderer source )
	{
		var yaw = player.EyeAngles.yaw;
		var go = new GameObject( false, "Cardboard Box decoy" )
		{
			WorldPosition = player.WorldPosition,
			WorldRotation = Rotation.FromYaw( yaw )
		};
		go.Tags.Add( "removable" );
		var decoy = go.AddComponent<CardboardDecoy>();
		decoy.Original = player.GameObject;
		decoy.Duck = player.IsDucking;
		decoy.RunSpeed = decoy.Duck ? 150 : 350;
		decoy.HullSize = new Vector3( player.BodyRadius * 2, player.BodyRadius * 2, player.CurrentHeight );
		var renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.Model = source.Model;
		renderer.Tint = source.Tint;
		renderer.BodyGroups = source.BodyGroups;
		renderer.MaterialGroup = source.MaterialGroup;
		renderer.Animation.Graph = source.Animation.Graph;
		renderer.CreateBoneObjects = true;
		decoy.Appearance = renderer;

		var collider = go.AddComponent<BoxCollider>();
		collider.Scale = decoy.HullSize;
		collider.Center = Vector3.Up * (decoy.HullSize.z * 0.5f);
		go.AddComponent<Rigidbody>().MotionEnabled = false;
		if ( player.Body.IsValid() ) go.AddComponent<PhysicsFilter>().Body = player.Body.GameObject;

		go.Enabled = true;
		go.NetworkSpawn();
	}

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer || !Appearance.IsValid() ) return;
		var speed = Moving ? RunSpeed : 0;
		var parameters = Appearance.Animation.Parameters;
		parameters.TrySet( "move_groundspeed", speed );
		parameters.TrySet( "move_x", speed );
		parameters.TrySet( "wish_groundspeed", speed );
		parameters.TrySet( "wish_x", speed );
		parameters.TrySet( "duck", Duck ? 1f : 0f );
		parameters.TrySet( "b_grounded", true );
		if ( _boxModel.IsValid() || Appearance.GetBoneObject( "hold_r" ) is not { IsValid: true } bone ) return;

		_boxModel = new GameObject( bone, false, "Decoy's cardboard box" );
		_boxModel.NetworkMode = NetworkMode.Never;
		var renderer = _boxModel.AddComponent<SkinnedModelRenderer>();
		var mounted = _boxModel.AddComponent<MountedModel>();
		mounted.MountName = Mount.GameId;
		mounted.ModelPath = "models/weapons/w_box.mdl";
		mounted.Renderer = renderer;
		_boxModel.Enabled = true;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( _removeAt is { } remove )
		{
			if ( remove <= 0 ) GameObject.Destroy();
			return;
		}

		var start = WorldPosition;
		var lift = Vector3.Up * (HullSize.z * 0.5f + 2);
		var end = start + WorldRotation.Forward * RunSpeed * Time.Delta;
		var path = Scene.Trace.Ray( start + lift, end + lift ).Size( HullSize ).IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "projectile" );
		if ( Original.IsValid() ) path = path.IgnoreGameObjectHierarchy( Original );
		var travel = path.Run();
		if ( travel.StartedSolid || (travel.EndPosition - start - lift).Length < RunSpeed * Time.Delta * 0.25f )
		{
			BeginRemoval();
			return;
		}

		var destination = travel.EndPosition - lift;
		var floor = Scene.Trace.Ray( destination + Vector3.Up * 4, destination + Vector3.Down * 18 )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "projectile", "playercontroller" ).Run();
		if ( !floor.Hit )
		{
			BeginRemoval();
			return;
		}
		WorldPosition = floor.HitPosition;
	}

	void BeginRemoval()
	{
		Moving = false;
		_removeAt ??= (TimeUntil)0.5f;
	}

	public void OnDamage( in DamageInfo damage )
	{
		if ( Networking.IsHost && damage.Damage > 0 ) BeginRemoval();
	}
}
