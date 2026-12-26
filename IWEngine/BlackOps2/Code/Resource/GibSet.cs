using BlackOps2.Formats;

namespace BlackOps2;

/// <summary>
/// The game has every body once more in halves, whole and with a limb missing. This puts them together into
/// bodies that have lost something, with the same bones as the body that they replace.
/// </summary>
sealed class GibSet
{
	/// <summary>One of the halves, moved onto the bones of the whole body.</summary>
	sealed class Part( ModelPiece[] pieces, Dictionary<string, BBox> limbs )
	{
		Mesh[] _meshes;
		public Dictionary<string, BBox> Limbs => limbs;
		public ModelPiece[] Pieces => pieces;
		public Mesh[] Meshes( MaterialCache materials ) => _meshes ??= pieces.Select( x => x.ToMesh( materials ) ).ToArray();
	}

	const string Upper = "upclean", Lower = "lowclean", Stump = "behead";
	/// <summary>From this many bones on it's a whole body without a head, not just the neck.</summary>
	const int WholeBody = 20;
	static Gibs[] Limbs => [Gibs.RightArm, Gibs.LeftArm, Gibs.RightLeg, Gibs.LeftLeg];

	readonly GameMount _host;
	readonly string _name;
	ZoneBone[] _bones;
	bool _wholeStump;
	readonly Dictionary<string, Part> _parts = [];
	readonly Dictionary<Gibs, Model> _models = [];
	readonly Dictionary<Gibs, Model> _limbs = [];

	GibSet( GameMount host, string name ) => (_host, _name) = (host, name);

	/// <summary>Read all parts of a body without holding up the game.</summary>
	public static async Task<GibSet> LoadAsync( GameMount host, string path )
	{
		if ( host.GetByPath( path ) is not ModelLoader body ) return null;
		var set = new GibSet( host, System.IO.Path.GetFileNameWithoutExtension( path ) );
		await GameTask.RunInThreadAsync( () => set.Read( body ) );
		await GameTask.MainThread();
		_ = set.LoadLimbs();
		return set;
	}

	/// <summary>What flies off can come a little later.</summary>
	async Task LoadLimbs()
	{
		foreach ( var limb in Limbs )
			if ( _host.FindModel( Find( SpawnName( limb ) ) ) is { } own && await ModelLoader.LoadPreparedAsync( own ) is { IsValid: true, IsError: false } model ) _limbs[limb] = model;
	}

	void Read( ModelLoader loader )
	{
		if ( loader.Read() is not { } body ) return;
		_bones = body.Model.Bones;
		foreach ( var kind in new[] { Upper, "rarmoff", "larmoff", Lower, "rlegoff", "llegoff", "legsoff", Stump } )
		{
			if ( ReadPart( loader, kind ) is not { } half ) continue;
			var pieces = Fit( half.Model.Bones, half.Pieces );
			foreach ( var piece in pieces ) _host.Materials.Prepare( piece.Material );
			_parts[kind] = new( pieces, BodyHitboxes.Measure( _bones, pieces ) );
			if ( kind == Stump ) _wholeStump = half.Model.Bones.Length >= WholeBody;
		}
		// The body itself, for those that only lose their head
		_parts[""] = new( body.Pieces, BodyHitboxes.Measure( _bones, body.Pieces ) );
	}

	/// <summary>Many zones have the same parts. The one of the body is in memory already, and others take over a second.</summary>
	(ZoneModel Model, ModelPiece[] Pieces)? ReadPart( ModelLoader body, string part )
	{
		if ( Find( part ) is not { } name ) return null;
		if ( body.ReadOther( name ) is { Pieces.Length: > 0 } near ) return near;
		return _host.GetByPath( _host.FindModel( name ) ) is ModelLoader loader ? loader.Read() : null;
	}

	/// <summary>Move something onto the bones of the body, by their names.</summary>
	ModelPiece[] Fit( ZoneBone[] bones, ModelPiece[] pieces )
	{
		int Own( int bone )
		{
			for ( ; bone >= 0; bone = bones[bone].Parent )
				if ( Array.FindIndex( _bones, x => x.Name.Equals( bones[bone].Name, StringComparison.OrdinalIgnoreCase ) ) is >= 0 and var found ) return found;
			return 0;
		}
		var map = bones.Select( ( _, i ) => Own( i ) ).ToArray();
		var place = _bones[map[0]].Place().ToWorld( bones[0].Place().ToLocal( global::Transform.Zero ) );
		return pieces.Select( x => x.Fit( place, map, new bool[bones.Length] ) ).Where( x => x is not null ).ToArray();
	}

	static string SpawnName( Gibs limb ) => limb switch { Gibs.RightArm => "rarmspawn", Gibs.LeftArm => "larmspawn", Gibs.RightLeg => "rlegspawn", _ => "llegspawn" };

	/// <summary>What the game calls a part of this body. Many bodies share parts, and every map has its own way to name them.</summary>
	string Find( string part ) => Names( part ).FirstOrDefault( x => _host.FindModel( x ) is not null );

	IEnumerable<string> Names( string part )
	{
		yield return $"{_name}_g_{part}";
		yield return $"{_name}_{part}";
		// c_zom_tomb_german_body_1a has c_zom_tomb_german_body_g_rarm_1a
		int last = _name.LastIndexOf( '_' );
		yield return $"{_name[..last]}_g_{part}{_name[last..]}";
		yield return $"{_name[..last]}_g_{(part.EndsWith( "off" ) && part != "legsoff" ? part[..^3] : part)}{_name[last..]}";
		yield return $"{_name[..last]}_g_{part}";
		if ( _name.LastIndexOf( "_body" ) is not (> 0 and var body) ) yield break;
		var family = _name[..body];
		var number = _name[(body + 5)..];
		// c_zom_zombie_buried_miner_body2 has c_zom_zombie_buried_miner_g_rarmoff2
		if ( number != "1" ) yield return $"{family}_g_{part}{number}";
		yield return $"{family}_g_{part}";
		// Others who wear the same
		foreach ( var other in new[] { "01", "1", "2", "" } )
		{
			yield return $"{family}_body{other}_g_{part}";
			yield return $"{family}_body{other}_{part}";
		}
		if ( _name.Contains( "_dlc0_" ) ) yield return $"c_zom_dlc0_zom_sol_body1_g_{part}";
		if ( part == Stump ) yield return _name.Contains( "guard" ) ? "c_zom_inmate_body2_g_behead" : "c_zom_zombie_scientist_body_g_behead";
		if ( part == Stump ) yield return "c_zom_zombie2_body01_g_behead";
		if ( !part.EndsWith( "spawn" ) ) yield break;
		if ( _name.Contains( "guard" ) ) yield return $"c_zom_inmate_g_{part}";
		if ( _name.Contains( "buried" ) || _name.Contains( "tomb" ) ) yield return $"c_zom_buried_g_{part}";
		yield return $"c_zom_zombie_g_{part}";
	}

	public bool CanLose( Gibs part ) => part switch
	{
		Gibs.Head => _parts.ContainsKey( Stump ),
		_ => PartsOf( part ) is not null
	};

	/// <summary>The halves that make up a body, or null if the game doesn't have them.</summary>
	Part[] PartsOf( Gibs lost )
	{
		var names = new List<string>();
		var limbs = lost & ~Gibs.Head;
		bool headless = lost.HasFlag( Gibs.Head );
		if ( limbs == Gibs.None ) names.Add( headless && _wholeStump ? Stump : "" );
		else
		{
			names.Add( lost.HasFlag( Gibs.RightArm ) ? "rarmoff" : lost.HasFlag( Gibs.LeftArm ) ? "larmoff" : Upper );
			names.Add( (lost & Gibs.Legs) switch { Gibs.Legs => "legsoff", Gibs.RightLeg => "rlegoff", Gibs.LeftLeg => "llegoff", _ => Lower } );
		}
		if ( headless && !_wholeStump ) names.Add( Stump );
		return names.All( _parts.ContainsKey ) ? names.Select( x => _parts[x] ).ToArray() : null;
	}

	/// <summary>The body without what it has lost, or null.</summary>
	public Model Get( Gibs lost )
	{
		if ( _models.TryGetValue( lost, out var model ) ) return model;
		return _models[lost] = _bones is not null && PartsOf( lost ) is { } parts ? Build( lost, parts ) : null;
	}

	Model Build( Gibs lost, Part[] parts )
	{
		var builder = Model.Builder.WithName( $"mount://{_host.Ident}/gibs/{_name}_{(int)lost}.vmdl" );
		ModelLoader.AddBones( builder, _bones );
		_host.RigFor( _name, _bones )?.AddTo( builder, _bones );
		var limbs = new Dictionary<string, BBox>( StringComparer.OrdinalIgnoreCase );
		foreach ( var (bone, box) in parts.SelectMany( x => x.Limbs ) )
			if ( !IsGone( bone, lost ) ) limbs[bone] = limbs.TryGetValue( bone, out var other ) ? other.AddBBox( box ) : box;
		BodyHitboxes.AddTo( builder, limbs );
		bool limp = BodyRagdoll.AddTo( builder, _bones, limbs, x => IsGone( x, lost ) );
		foreach ( var mesh in parts.SelectMany( x => x.Meshes( _host.Materials ) ) ) builder.AddMesh( mesh );
		ModelLoader.AddShape( builder, parts.SelectMany( x => x.Pieces ).ToArray(), !limp );
		return builder.Create();
	}

	/// <summary>Arms come off at the elbow and legs at the knee.</summary>
	internal static bool IsGone( string bone, Gibs lost )
	{
		bool right = bone.EndsWith( "_ri" );
		if ( bone.StartsWith( "j_elbow" ) || bone.StartsWith( "j_wrist" ) ) return lost.HasFlag( right ? Gibs.RightArm : Gibs.LeftArm );
		if ( bone.StartsWith( "j_knee" ) || bone.StartsWith( "j_ankle" ) ) return lost.HasFlag( right ? Gibs.RightLeg : Gibs.LeftLeg );
		return bone == "j_head" && lost.HasFlag( Gibs.Head );
	}

	/// <summary>What flies off, or null.</summary>
	public Model LimbOf( Gibs part ) => _limbs.GetValueOrDefault( part );

	/// <summary>The bone where it comes off.</summary>
	public static string BoneOf( Gibs part ) => part switch { Gibs.RightArm => "j_elbow_ri", Gibs.LeftArm => "j_elbow_le", Gibs.RightLeg => "j_knee_ri", Gibs.LeftLeg => "j_knee_le", _ => "j_neck" };
}
