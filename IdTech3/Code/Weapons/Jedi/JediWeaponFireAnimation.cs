namespace IdTech3.jedi;

/// <summary>Original first-person tag_weapon motion: CG_MapTorsoToWeaponFrame, attack frames 1–6.</summary>
public sealed class JediWeaponFireAnimation
{
	private readonly Transform[] tags;
	public float Fps
	{
		get;
	}
	public string Source
	{
		get;
	}
	public float Duration => 7 / Fps;
	private JediWeaponFireAnimation( Transform[] frames, float fps, string source )
	{
		tags = frames;
		Fps = fps;
		Source = source;
	}
	public static JediWeaponFireAnimation Load( JediAcademyMount mount, JediWeaponId id )
	{
		if ( id == JediWeaponId.Saber )
			return null;
		string path = JediWeapons.Get( id ).Model;
		path = "models/weapons2/" + (path.EndsWith( "_w.glm" ) ? path[..^6] : path.EndsWith( "_proj.glm" ) ? path[..^9] : path[..^4]) + "_hand.md3";
		var bytes = mount.ReadFile( path );
		if ( bytes == null )
			return null;
		var r = new GhoulBinary( bytes );
		r.Range( 0, 108 );
		if ( r.Text( 0, 4 ) != "IDP3" || r.Int( 4 ) != 15 )
			throw new InvalidDataException( "Invalid weapon-hand MD3" );
		int count = r.Count( 76, 1024 ), number = r.Count( 80, 64 ), offset = r.Int( 96 );
		r.Range( offset, (long)count * number * 112 );
		int index = Enumerable.Range( 0, number ).FirstOrDefault( i => r.Text( offset + i * 112, 64 ) == "tag_weapon", -1 );
		if ( index < 0 || count < 7 )
			return null;
		var frames = Enumerable.Range( 0, 7 ).Select( frame => { int tag = offset + (frame * number + index) * 112; return new Transform( r.Vector( tag + 64 ), Rotation.LookAt( r.Vector( tag + 76 ), r.Vector( tag + 100 ) ) ); } ).ToArray();
		var glm = GlmMesh.Parse( mount.ReadFile( "models/players/kyle/model.glm" ) );
		string clip = id is JediWeaponId.BlasterPistol or JediWeaponId.Bryar ? "both_attack2" : id == JediWeaponId.Thermal ? "both_thermal_throw" : "both_attack3";
		float fps = mount.LoadCharacterClips( glm, mount.LoadSkeleton( glm ) ).First( c => c.Name == clip ).Fps;
		return new( frames, Math.Max( Math.Abs( fps ), 1 ), path );
	}
	public Transform Sample( float seconds )
	{
		if ( seconds < 0 || seconds >= Duration )
			return Transform.Zero;
		float frame = seconds * Fps;
		int first = (int)frame + 1;
		float blend = frame % 1;
		var a = first < tags.Length ? tags[first] : tags[0];
		var b = first + 1 < tags.Length ? tags[first + 1] : tags[0];
		return tags[0].ToLocal( new Transform( Vector3.Lerp( a.Position, b.Position, blend ), Rotation.Slerp( a.Rotation, b.Rotation, blend ) ) );
	}
}
