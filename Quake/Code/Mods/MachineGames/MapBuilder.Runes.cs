namespace Quake;

partial class MapBuilder
{
	private readonly bool machineCampaign = string.Equals( System.IO.Path.GetFileName( PakDir ), "mg1", System.StringComparison.OrdinalIgnoreCase );

	private static int FirstRune( int mask ) => mask == 0 ? 1 : mask & -mask;

	private void AddRuneShellMotion( BSP.File file, GameObject panel, string name, Vector3 offset )
	{
		if ( string.IsNullOrEmpty( name ) ) return;
		Sandbox.Mapping.Door slide = null;
		foreach ( var opener in file.Entities )
		{
			if ( opener.TypeName != "mge2m2_rune_egg_opener" || opener.GetString( "target" ) != name ) continue;
			if ( slide is null )
			{
				var motor = new GameObject( true, "Rune shell" ) { WorldTransform = panel.WorldTransform };
				panel.SetParent( motor, true );
				slide = motor.AddComponent<Sandbox.Mapping.Door>();
				slide.Mode = Sandbox.Mapping.Door.DoorMode.Sliding;
				slide.SlideOffset = offset;
				slide.Speed = 500;
				slide.AutoClose = slide.IsUsable = false;
				slide.OpenSound = BuildSoundEvent( DoorSounds[1].Move );
				slide.OpenFinishedSound = BuildSoundEvent( DoorSounds[1].Stop );
			}
			RegisterInput( opener.TargetName, slide, nameof( slide.Open ), passUser: true );
		}
	}

	private string RuneModel( int mask )
	{
		int number = System.Numerics.BitOperations.Log2( (uint)mask ) + 1;
		return Host.AssetPath( PakDir, machineCampaign ? $"progs/mg1_rune{number}.mdl" : $"progs/end{number}.mdl", "vmdl" );
	}

	private RuneGate AddRuneGate( GameObject go, int mask, bool final, bool inverse )
	{
		var gate = go.AddComponent<RuneGate>();
		gate.Mask = mask;
		gate.Final = final;
		gate.Inverse = inverse;
		runes.Gates = [.. runes.Gates, gate];
		return gate;
	}

	private void AddRuneRelay( BSP.Entity entity, GameObject world )
	{
		var flags = entity.SpawnFlags;
		if ( (flags & 32768) != 0 ) return;
		var relay = new GameObject( world, true, entity.TargetName ?? entity.TypeName ).AddComponent<Mods.Mg3.RuneRelay>();
		relay.Progress = runes;
		relay.Mask = flags & 15;
		if ( entity.TypeName == "trigger_bloodynightmare_relay" )
		{
			static int CampaignFlags( int bits ) => ((bits & 1) << 6) | ((bits & 2) << 7) | ((bits & 4) << 5);
			relay.CheckCampaignFlags = true;
			relay.RequiredCampaignFlags = CampaignFlags( flags );
			relay.ExcludedCampaignFlags = CampaignFlags( flags >> 3 );
		}
		else if ( entity.TypeName == "trigger_rune_counter" )
		{
			relay.Minimum = entity.GetNonZeroInt( "count", 2 );
		}
		RegisterInput( entity.TargetName, relay, nameof( relay.Activate ), passUser: true );
		RegisterRemoval( entity.TargetName, relay );
		Wire( entity, action => relay.Output = action );
	}

	private void AddRuneIndicator( BSP.Entity entity, GameObject world )
	{
		int flags = entity.SpawnFlags;
		int mask = FirstRune( flags & 63 );
		if ( RuneModel( mask ) is not { } path || Model.Load( path ) is not { IsError: false } model ) return;
		var go = new GameObject( world, true, entity.TypeName ) { WorldTransform = entity.Transform, NetworkMode = NetworkMode.Object };
		var indicator = go.AddComponent<Mods.MachineGames.RuneIndicator>();
		indicator.Visual = go.AddComponent<ModelRenderer>();
		indicator.Visual.Model = model;
		indicator.Progress = runes;
		indicator.Mask = mask;
		indicator.StartsLit = (flags & 64) != 0;
		Wire( entity, action => indicator.OnLit = action );
		RegisterInput( entity.TargetName, indicator, nameof( indicator.Light ) );
	}
}
