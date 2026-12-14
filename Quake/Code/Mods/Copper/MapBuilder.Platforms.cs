namespace Quake;

partial class MapBuilder
{
	private void AddCopperPlatform( BSP.Entity entity, GameObject go, Model model, Vector3 modelCenter )
	{
		go.NetworkMode = NetworkMode.Object;
		go.AddComponent<ModelRenderer>().Model = model;
		if ( entity.GetInt( "solid" ) != -1 )
		{
			go.Tags.Add( "world" );
			go.AddComponent<ModelCollider>().Model = model;
			var body = go.AddComponent<Rigidbody>();
			body.MotionEnabled = false;
			body.CollisionEventsEnabled = body.CollisionUpdateEventsEnabled = true;
		}

		var platform = go.AddComponent<Mods.Copper.BobbingPlatform>();
		Vector3 first = entity.GetVector( "pos1" ), second = entity.GetVector( "pos2" );
		if ( first == Vector3.Zero && second == Vector3.Zero )
		{
			var offset = MoveDirection( entity ) * (entity.GetNonZeroFloat( "distance", 64 ) * 0.5f);
			first = entity.Position + offset;
			second = entity.Position - offset;
		}
		platform.First = modelCenter + first;
		platform.Second = modelCenter + second;
		float period = entity.GetFloat( "wait" );
		platform.Period = period > 0 ? period : 4;
		platform.StartPhase = entity.GetFloat( "delay" );
		int flags = entity.SpawnFlags;
		platform.StartsOff = (flags & 1) != 0;
		platform.Crusher = (flags & 2) != 0;
		float damage = entity.GetFloat( "dmg" );
		platform.Damage = damage switch { 0 => 2, -1 => 0, _ => damage };
		int sounds = entity.GetInt( "sounds" );
		string Sample( string key, int index )
		{
			var sample = sounds switch
			{
				1 => $"plats/train{index}.wav", 2 => $"plats/plat{index}.wav", _ => entity.GetString( key )
			};
			return string.IsNullOrEmpty( sample ) ? null : Host.AssetPath( PakDir, $"sound/{sample}", "vsnd" );
		}
		platform.MoveSound = Sample( "noise1", 1 );
		platform.StopSound = Sample( "noise", 2 );
		go.LocalPosition = platform.PositionAt( platform.StartPhase );
		RegisterInput( entity.TargetName, platform, nameof( platform.Toggle ) );
		RegisterRemoval( entity.TargetName, platform );
	}
}
