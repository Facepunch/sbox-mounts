using IWEngine.WorldAtWar.Formats;

namespace IWEngine.WorldAtWar;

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

	const string Upper = "upclean", Lower = "lowclean", Stump = "behead", Open = "torso";
	static Gibs[] Limbs => [Gibs.RightArm, Gibs.LeftArm, Gibs.RightLeg, Gibs.LeftLeg];

	readonly GameMount _host;
	readonly string _name;
	ZoneBone[] _bones;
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
			if ( _host.FindModel( Find( SpawnName( limb ) ) ) is { } own && await PreparedModel.LoadAsync( own ) is { IsValid: true, IsError: false } model ) _limbs[limb] = model;
	}

	void Read( ModelLoader loader )
	{
		if ( loader.Read() is not { } body ) return;
		_bones = body.Model.Bones;
		foreach ( var kind in new[] { Upper, "rarmoff", "larmoff", Open, Lower, "rlegoff", "llegoff", "legsoff", Stump } )
		{
			if ( ReadPart( kind ) is not { } half ) continue;
			var pieces = Fit( half.Model.Bones, half.Pieces );
			foreach ( var piece in pieces ) _host.Materials.Prepare( piece.Material );
			_parts[kind] = new( pieces, BodyHitboxes.Measure( _bones.Places(), pieces ) );
		}
		// The body itself, for those that only lose their head
		_parts[""] = new( body.Pieces, BodyHitboxes.Measure( _bones.Places(), body.Pieces ) );
	}

	(ZoneModel Model, ModelPiece[] Pieces)? ReadPart( string part ) => Find( part ) is { } name && _host.GetByPath( _host.FindModel( name ) ) is ModelLoader loader ? loader.Read() : null;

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

	/// <summary>What the game calls a part of this body. All Germans share theirs, in two shades.</summary>
	string Find( string part ) => Names( part ).FirstOrDefault( x => _host.FindModel( x ) is not null );

	IEnumerable<string> Names( string part )
	{
		if ( part == Stump ) return ["char_ger_honorgd_zomb_behead"];
		var family = _name.StartsWith( "char_jap" ) ? "char_jap_impinf_body5z" : _name.EndsWith( "_2" ) ? "char_ger_honorgd_body1_2" : "char_ger_honorgd_body1";
		// Some come in two versions
		return new[] { family, "char_ger_honorgd_body1" }.SelectMany( x => new[] { $"{x}_g_{part}", $"{x}_g_{part}_1" } );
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
		if ( limbs == Gibs.None ) names.Add( "" );
		else
		{
			names.Add( lost.HasFlag( Gibs.Guts ) ? Open : lost.HasFlag( Gibs.RightArm ) ? "rarmoff" : lost.HasFlag( Gibs.LeftArm ) ? "larmoff" : Upper );
			names.Add( (lost & Gibs.Legs) switch { Gibs.Legs => "legsoff", Gibs.RightLeg => "rlegoff", Gibs.LeftLeg => "llegoff", _ => Lower } );
		}
		if ( headless ) names.Add( Stump );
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
		var rig = _host.RigFor( _name, _bones );
		var bones = rig?.Complete( _bones ) ?? _bones;
		ModelShapes.AddBones( builder, bones.Places() );
		rig?.AddTo( builder, bones );
		var limbs = new Dictionary<string, BBox>( StringComparer.OrdinalIgnoreCase );
		foreach ( var (bone, box) in parts.SelectMany( x => x.Limbs ) )
			if ( !IsGone( bone, lost ) ) limbs[bone] = limbs.TryGetValue( bone, out var other ) ? other.AddBBox( box ) : box;
		IWEngine.Limbs.AddTo( builder, limbs );
		bool limp = BodyRagdoll.AddTo( builder, _bones.Places(), limbs, x => IsGone( x, lost ) );
		foreach ( var mesh in parts.SelectMany( x => x.Meshes( _host.Materials ) ) ) builder.AddMesh( mesh );
		ModelShapes.AddShape( builder, parts.SelectMany( x => x.Pieces ).ToArray(), !limp );
		return builder.Create();
	}

	/// <summary>Arms come off at the elbow and legs at the knee.</summary>
	internal static bool IsGone( string bone, Gibs lost )
	{
		bool right = bone.EndsWith( "_ri" );
		if ( bone.StartsWith( "j_elbow" ) || bone.StartsWith( "j_wrist" ) ) return right ? lost.HasFlag( Gibs.RightArm ) : (lost & (Gibs.LeftArm | Gibs.Guts)) != Gibs.None;
		if ( bone.StartsWith( "j_knee" ) || bone.StartsWith( "j_ankle" ) ) return lost.HasFlag( right ? Gibs.RightLeg : Gibs.LeftLeg );
		return bone == "j_head" && lost.HasFlag( Gibs.Head );
	}

	/// <summary>What flies off, or null.</summary>
	public Model LimbOf( Gibs part ) => _limbs.GetValueOrDefault( part );

	/// <summary>The bone where it comes off.</summary>
	public static string BoneOf( Gibs part ) => part switch { Gibs.RightArm => "j_elbow_ri", Gibs.LeftArm => "j_elbow_le", Gibs.RightLeg => "j_knee_ri", Gibs.LeftLeg => "j_knee_le", Gibs.Guts => "j_spineupper", _ => "j_neck" };
}
