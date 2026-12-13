namespace Quake;

partial class MapBuilder
{
	private readonly System.Random sceneryRandom = new( 0 );

	private void SpawnCustomScenery( BSP.Entity entity, string modelFile )
	{
		int flags = entity.SpawnFlags;
		bool isStatic = (flags & 32) != 0;
		int Pose( string key, string rangeKey )
		{
			int pose = entity.GetInt( key );
			if ( pose > 0 ) return pose;
			var range = entity.GetVector( rangeKey );
			if ( range.z < 0 ) return (int)range.x;
			if ( isStatic || range.z > 0 || range.y <= range.x ) return (int)range.z;
			return sceneryRandom.Next( (int)range.x, (int)range.y + 1 );
		}

		var renderer = SpawnScenery( entity, modelFile, Pose( "frame", "pos1" ) );
		if ( !renderer.IsValid() ) return;
		int skin = Pose( "skin", "pos2" );
		if ( skin > 0 && skin < renderer.Model.MaterialGroupCount ) renderer.MaterialGroup = $"Skin {skin}";
		float alpha = entity.GetFloat( "alpha" );
		if ( alpha > 0 && alpha < 1 ) renderer.Tint = Color.White.WithAlpha( alpha );

		var angles = entity.GetAngles( "mangle", entity.Angles );
		if ( entity.GetFloat( "angle" ) == -1 || entity.GetInt( "ideal_yaw" ) == 1 )
			angles.yaw = sceneryRandom.Next( 360 );
		renderer.WorldRotation = Rotation.From( angles );
		renderer.WorldPosition += entity.GetVector( "view_ofs" );

		bool hidden = (flags & 65) != 0;
		if ( !isStatic ) AddEntitySwitch( entity, !hidden, true, renderer );
		else renderer.Enabled = !hidden;
	}
}
