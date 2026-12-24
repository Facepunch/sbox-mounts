using CrazyTaxi.Formats;

namespace CrazyTaxi.Resource;

/// <summary>
/// A stage as a scene: the Arcade or the Original city, or one of Crazy Box's challenges (<paramref name="challenge"/> is
/// its slot, -1 for a city). Its world pieces (already in place), the objects its objDC puts down, what moves in it, the
/// game's light, and the taxi's start.
/// </summary>
sealed class StageLoader( int stage, int challenge ) : SceneLoader<CrazyTaxiMount>
{
	public override string Title => challenge < 0 ? $"Crazy Taxi - {CrazyTaxiMount.StageNames[stage - 1]}" : $"Crazy Taxi - {GameExe.Challenges[challenge]}";

	/// <summary>
	/// The pictures of the cities' destinations (Landdc1-2.afs, 128 x 128, 16 bits) stand for the cities in the menus: the
	/// cable car's turntable and the train at its station. The game has none of the Crazy Box's challenges; theirs were taken
	/// in the maps and lie in Mounts/crazytaxi/thumbs, where the engine finds them compiled.
	/// </summary>
	protected override Texture GetThumbnail()
	{
		if ( challenge >= 0 || Host.Picture( stage, stage == 1 ? 3 : 25 ) is not { } picture ) return null;
		// Without its white frame, and as wide as the menu shows it
		const int size = 128, frame = 2, width = size - 2 * frame, height = width * 9 / 16, top = 30;
		var data = new byte[width * height * 4];
		for ( int y = 0; y < height; y++ ) picture.AsSpan( ((y + top) * size + frame) * 4, width * 4 ).CopyTo( data.AsSpan( y * width * 4 ) );
		return Texture.Create( width, height, ImageFormat.RGBA8888 ).WithName( $"{Path}.picture" ).WithData( data ).Finish();
	}

	protected override void BuildScene()
	{
		var host = Host;
		host.Ready( stage );
		var world = new GameObject( true, "world" );
		world.Tags.Add( "world" );

		var pieces = challenge < 0 ? Enumerable.Range( 0, host.Binc( stage ).Entries.Length ).ToList() : host.Exe.ChallengePieces( challenge );
		var drawn = pieces.ToDictionary( i => i, i => Draw( world, $"binc_{i:D3}", Model.Load( host.FullPath( CrazyTaxiMount.WorldPiecePath( stage, i ), "vmdl" ) ) ) );
		_sight = new GameObject( true, "sight" ).AddComponent<CrazyTaxiSight>();
		Sights( drawn );

		var solid = new GameObject( world, true, "collision" );
		var collision = solid.AddComponent<ModelCollider>();
		collision.Model = Model.Load( host.FullPath( CrazyTaxiMount.CollisionPath( stage, challenge ), "vmdl" ) );
		collision.Static = true;
		solid.Tags.Add( "crazytaxi_ground" );

		var shadows = new GameObject( true, "shadows" );
		foreach ( var address in host.Exe.ShadowVolumes( stage ) )
		{
			var volume = new GameObject( shadows, true, $"volume_{address:X8}" ).AddComponent<CrazyTaxiShadowVolume>();
			volume.Model = host.VolumeAt( address, stage );
			_sight.Shadows.Add( volume );
		}

		PlaceObjects();
		new Movers( host, stage, _sight ).Build();
		if ( challenge == 2 )
		{
			var balloons = new GameObject( true, "balloons" );
			for ( uint i = 0; i < 20; i++ )
			{
				var paint = host.Exe.ReadVector( 0x0056E2E0 + 12 * (i % 10) );
				CrazyTaxiBalloon.Make( host, balloons, host.Exe.ReadVector( 0x0056E1F0 + 12 * i ), new Color( paint.x, paint.y, paint.z ), stage );
			}
		}
		// Crazy Box's second is the only one of them with water
		if ( challenge is < 0 or 1 )
		{
			var water = new GameObject( true, "splashes" ).AddComponent<CrazyTaxiWater>();
			water.Stage = stage;
			water.Challenge = challenge;
		}
		if ( Traffic.Any( host.Exe, stage, challenge ) )
		{
			var traffic = new GameObject( true, "traffic" ).AddComponent<CrazyTaxiTraffic>();
			traffic.Stage = stage;
			traffic.Challenge = challenge;
			traffic.Sight = _sight;
		}
		if ( challenge < 0 )
		{
			var people = new GameObject( true, "people" ).AddComponent<CrazyTaxiPeople>();
			people.Stage = stage;
			people.Sight = _sight;
		}
		if ( Fares.Read( host.Exe, stage, challenge ).Count > 0 )
		{
			var fares = new GameObject( true, "fares" ).AddComponent<CrazyTaxiFares>();
			fares.Stage = stage;
			fares.Challenge = challenge;
			fares.Sight = _sight;
		}
		if ( CrazyTaxiFigures.Any( stage, challenge ) )
		{
			var figures = new GameObject( true, "figures" ).AddComponent<CrazyTaxiFigures>();
			figures.Stage = stage;
			figures.Challenge = challenge;
			figures.Sight = _sight;
		}
		Light();
		Spawn();
	}

	static GameObject Draw( GameObject parent, string name, Model model )
	{
		var go = new GameObject( parent, true, name );
		go.AddComponent<ModelRenderer>().Model = model;
		return go;
	}

	CrazyTaxiSight _sight;

	/// <summary>Hands the sight component what the game shows from where (<see cref="Sight"/>).</summary>
	void Sights( Dictionary<int, GameObject> drawn )
	{
		var sight = new Sight( Host.Exe );
		_sight.Pieces = sight.Pieces( stage ).Select( p => new CrazyTaxiSight.Item
		{
			Renderer = drawn.GetValueOrDefault( p.Entry )?.GetComponent<ModelRenderer>(),
			Center = Conv.Position( p.Center ),
		} ).ToList();
		_sight.Below = -500 * Conv.Scale;
		_sight.ShadowLimit = 3000 * Conv.Scale;

		List<List<Sight.Seen>> lists;
		if ( challenge >= 0 ) lists = new() { sight.Challenge( challenge ) };
		else if ( stage == 1 )
		{
			var road = Host.Exe.Route( 1, 0, Host.SplFile( 1 ) ).Points;
			_sight.Places = road.Select( Conv.Position ).ToList();
			lists = Enumerable.Range( 0, road.Count ).Select( sight.Arcade ).ToList();
		}
		else
		{
			_sight.Station = true;
			_sight.Districts = Enumerable.Range( 0, Formats.Sight.Districts ).SelectMany( sight.District )
				.Select( c => { var p = Conv.Position( new Vector3( c.x, 0, c.y ) ); return new Vector2( p.x, p.y ); } ).ToList();
			lists = Enumerable.Range( 0, Formats.Sight.Districts ).Select( sight.Original ).ToList();
		}
		_sight.Starts.Add( 0 );
		foreach ( var list in lists )
		{
			foreach ( var s in list )
			{
				_sight.Seen.Add( s.Piece );
				_sight.Limits.Add( s.Limit * Conv.Scale * (s.Below ? -1 : 1) );
			}
			_sight.Starts.Add( _sight.Seen.Count );
		}
	}

	void PlaceObjects()
	{
		var (first, end) = challenge < 0 ? (0, int.MaxValue) : GameExe.ChallengeObjects( challenge );
		var objects = new GameObject( true, "objects" );
		foreach ( var p in ObjDC.Read( Host.ObjFile( stage ), first, end ) )
		{
			if ( Host.ModelAt( Host.Exe.ObjectModel( p.Type, p.Variant ), stage ) is null ) { Log.Warning( $"{Title}: object {p.Type}:{p.Variant} has no model" ); continue; }
			var go = new GameObject( objects, true, $"object_{p.Type}_{p.Variant}" );
			go.WorldPosition = Conv.Position( p.Position );
			go.WorldRotation = Conv.ObjectRotation( p.Angle, Host.Exe.ObjectTilt( p.Type ) );
			CrazyTaxiProp.Dress( Host, go, stage, p.Type, p.Variant );
			go.GetComponent<Rigidbody>().StartAsleep = true;
			// Drawn within 1000 units
			_sight.Others.Add( new() { Renderer = go.GetComponent<ModelRenderer>(), Limit = 1000 * Conv.Scale } );
		}
	}

	/// <summary>
	/// The game's light (FUN_004FB350 aims it, FUN_00498DC0 fills it in): white, 0x2200 of a turn up and 0x2900 round, 0x6100
	/// round in Crazy Flag, with 0.4 ambient. Its materials light themselves by it (crazytaxi_lit.shader); the engine's sun and
	/// ambient are the same light for everything that isn't the game's. It casts no shadows: those are volumes (CrazyTaxiShadows).
	/// </summary>
	void Light()
	{
		float up = 0x2200 * MathF.PI * 2 / 65536, round = (challenge == 1 ? 0x6100 : 0x2900) * MathF.PI * 2 / 65536;
		var towards = Conv.Direction( new Vector3( MathF.Sin( round ) * MathF.Cos( up ), MathF.Sin( up ), MathF.Cos( round ) * MathF.Cos( up ) ) );

		var go = new GameObject( true, "light" );
		go.WorldRotation = Rotation.LookAt( -towards );
		go.AddComponent<CrazyTaxiLight>().Direction = towards;
		var sun = go.AddComponent<DirectionalLight>();
		sun.LightColor = Color.White;
		sun.Shadows = false;

		var ambient = new GameObject( true, "ambient" );
		ambient.AddComponent<AmbientLight>().Color = Color.White * 0.4f;
		var sky = ambient.AddComponent<SkyBox2D>();
		sky.SkyMaterial = Material.Load( Host.FullPath( challenge < 0 ? "materials/sky_dome" : "materials/sky_dome_crazybox", "vmat" ) );
		sky.SkyIndirectLighting = false;

		// The materials give final screen colours: shown as they are, no eye adaptation or filmic curve
		var tone = ambient.AddComponent<Tonemapping>();
		tone.Mode = Tonemapping.TonemappingMode.Linear;
		tone.AutoExposureEnabled = false;
		// The Sandbox game's camera blooms and darkens its corners, which the game doesn't: the volume's own win over them
		ambient.AddComponent<Bloom>().Strength = 0;
		ambient.AddComponent<Vignette>().Intensity = 0;
		var volume = ambient.AddComponent<PostProcessVolume>();
		volume.SceneVolume = new Sandbox.Volumes.SceneVolume { Type = Sandbox.Volumes.SceneVolume.VolumeTypes.Infinite };
		volume.EditorPreview = true;
		ambient.AddComponent<CrazyTaxiShadows>().Shade = Material.Load( Host.FullPath( "materials/shade", "vmat" ) );
	}

	/// <summary>
	/// Where the taxi starts, as FUN_00518F30 puts it: in the Arcade at the end of route 0 and 135 units on, heading 0x5000;
	/// in the Original at a spot of its own, heading 0x349F; in a challenge by the exe's table.
	/// </summary>
	void Spawn()
	{
		var exe = Host.Exe;
		var (at, heading) = challenge >= 0 ? exe.ChallengeStart( challenge )
			: stage == 1 ? (exe.Route( 1, 0, Host.SplFile( 1 ) ).Points[^1] + new Vector3( 0, 0, 135 ), 0x5000)
			: (new Vector3( exe.ReadF32( 0x005A07F0 ), exe.ReadF32( 0x005A07EC ), exe.ReadF32( 0x005A07E8 ) ), 0x349F);

		var start = Conv.Position( at );
		// In the Arcade someone stands right ahead: two feet back from them
		if ( stage == 1 ) start -= Conv.Facing( heading ).Normal * 24;

		var spawn = new GameObject( true, "spawn" );
		spawn.WorldPosition = start + Vector3.Up * 24;
		spawn.WorldRotation = Rotation.LookAt( Conv.Facing( heading ) );
		spawn.AddComponent<SpawnPoint>();
		spawn.Tags.Add( "map_preview" );
	}
}
