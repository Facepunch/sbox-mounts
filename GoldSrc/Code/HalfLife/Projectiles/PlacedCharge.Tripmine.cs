namespace GoldSrc.HalfLife;

public sealed partial class PlacedCharge
{
	TimeUntil _arm, _nextCheck;
	TimeUntil? _detonateAt;
	float _mineHealth = 1;
	bool _disarmed;

	[Sync( SyncFlags.FromHost ), Change( nameof( RefreshMineCollider ) )] float BeamFraction { get; set; } = -1;
	bool Armed => BeamFraction >= 0;
	LineRenderer _beam;
	GameObject _support;
	Transform _supportPose;
	SoundHandle _chargeSound;

	internal static void Attach( PlayerController player, SceneTraceResult hit )
	{
		var go = new GameObject( false, "Laser tripmine" );
		go.WorldPosition = hit.EndPosition + hit.Normal * 8;
		go.WorldRotation = Rotation.LookAt( hit.Normal );
		var renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.Model = Model.Load( "mount://hl1/valve/models/v_tripmine.mdl.vmdl" );
		PoseMine( renderer, "world" );
		var collider = go.AddComponent<BoxCollider>();
		collider.Scale = Vector3.One * 16;
		collider.IsTrigger = true;
		var charge = go.AddComponent<PlacedCharge>();
		charge.Thrower = player.GameObject;
		charge.IsMine = true;
		charge._arm = 2.5f;
		charge._support = hit.GameObject;
		if ( charge._support.IsValid() ) charge._supportPose = charge._support.WorldTransform;
		go.Enabled = true;
		go.NetworkSpawn( true, null );
		charge.PlayMineSound( false );
	}

	protected override void OnStart()
	{
		if ( IsMine ) RefreshMineCollider( BeamFraction, BeamFraction );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayMineSound( bool armed )
	{
		if ( Application.IsDedicatedServer || Sandbox.Mounting.Directory.Get( "hl1" ) is not HalfLifeMount mount ) return;
		_chargeSound?.Stop();
		var audio = mount.NpcAudio;
		if ( armed ) NpcAudio.Play( audio.Find( "weapons/mine_activate.wav" ), WorldPosition, 0.5f, 0.75f );
		else
		{
			NpcAudio.Play( audio.Find( "weapons/mine_deploy.wav" ), WorldPosition );
			_chargeSound = NpcAudio.Play( audio.Find( "weapons/mine_charge.wav" ), WorldPosition, 0.2f );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void StopChargeSound() => _chargeSound?.Stop();

	protected override void OnDisabled() => _chargeSound?.Stop();

	internal static void PoseMine( SkinnedModelRenderer renderer, string pose )
	{
		var body = 3;
		foreach ( var part in renderer.Model.Parts.All )
		{
			if ( part.Choices.Count == 0 ) continue;
			renderer.SetBodyGroup( part.Name, body % part.Choices.Count );
			body /= part.Choices.Count;
		}
		renderer.UseAnimGraph = false;
		renderer.Sequence.Name = pose;
	}

	void RefreshMineCollider( float before, float after )
	{
		if ( GetComponent<BoxCollider>() is { } collider ) collider.IsTrigger = after < 0;
	}

	void CheckMine()
	{
		if ( _detonateAt is { } delay )
		{
			if ( delay > 0 ) return;
			if ( _disarmed ) GameObject.Destroy();
			else Detonate();
			return;
		}
		if ( _nextCheck > 0 ) return;
		_nextCheck = 0.1f;
		if ( _support is not null && (!_support.IsValid() || _support.WorldTransform != _supportPose) )
		{
			if ( Armed ) TriggerMine();
			else
			{
				var prefab = GameObject.GetPrefab( "mount://hl1/entities/items/weapon_tripmine.prefab" );
				if ( prefab.IsValid() )
					prefab.Clone( new Transform( WorldPosition + WorldRotation.Forward * 24, WorldRotation ) ).NetworkSpawn( true, null );
				GameObject.Destroy();
			}
			return;
		}
		if ( _arm > 0 ) return;
		var start = WorldPosition;
		var hit = Scene.Trace.Ray( start, start + WorldRotation.Forward * 2048 ).IgnoreGameObjectHierarchy( GameObject ).Run();
		if ( Armed )
		{
			if ( System.MathF.Abs( BeamFraction - hit.Fraction ) > 0.001f ) TriggerMine();
			return;
		}

		BeamFraction = hit.Fraction;
		PlayMineSound( true );
	}

	protected override void OnUpdate()
	{
		if ( !IsMine || !Armed || _beam.IsValid() || Application.IsDedicatedServer ) return;
		var visual = new GameObject( GameObject, false, "Tripmine beam" ) { NetworkMode = NetworkMode.Never };
		_beam = visual.AddComponent<LineRenderer>();
		_beam.UseVectorPoints = true;
		_beam.VectorPoints = [WorldPosition, WorldPosition + WorldRotation.Forward * (2048 * BeamFraction)];
		_beam.Width = 1;
		_beam.Color = new Color( 0, 214f / 255, 198f / 255, 64f / 255 );
		if ( Sandbox.Mounting.Directory.Get( "hl1" ) is HalfLifeMount mount )
			_beam.Texturing = TrailTextureConfig.Default with { Material = mount.GetTrailMaterial( "laserbeam" ), Scroll = 255f / 128 };
		_beam.Additive = true;
		_beam.Opaque = _beam.CastShadows = false;
		visual.Enabled = true;
	}
}
