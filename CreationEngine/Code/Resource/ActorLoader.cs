using System.Runtime.InteropServices;
using CreationEngine.Formats;
using static CreationEngine.Units;

namespace CreationEngine;

/// <summary>
/// Builds an actor's model out of its body, what it wears and its face, along with its animations and ragdoll.
/// </summary>
public sealed class ActorLoader( LoadOrder plugins, ActorForm actor, RaceForm race, string skeletonPath, ActorClips clips ) : ResourceLoader<CreationMount>
{
	const int FirstBodyPart = 30, FirstHeadPart = 130;
	const uint BodySlot = 1 << 2, HandsSlot = 1 << 3;
	const float FrameRate = 30;

	readonly int sex = actor.IsFemale ? 1 : 0;

	[StructLayout( LayoutKind.Sequential )]
	struct SkinnedVertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.Tangent] public Vector4 Tangent;
		[VertexLayout.TexCoord] public Vector2 TexCoord;
		[VertexLayout.Color] public Color32 Color;
		[VertexLayout.BlendIndices] public Color32 BlendIndices;
		[VertexLayout.BlendWeight] public Color32 BlendWeights;
	}

	protected override object Load()
	{
		var skeleton = new NifSkeleton( new NifFile( Host.ReadFile( skeletonPath ) ) );
		var bones = skeleton.Bones.Select( x => ToTransform( x.World ) ).ToArray();
		var builder = Model.Builder.WithName( Path );
		for ( int i = 0; i < bones.Length; i++ )
			builder.AddBone( skeleton.Bones[i].Name, bones[i].Position, bones[i].Rotation, skeleton.Bones[i].Parent < 0 ? null : skeleton.Bones[skeleton.Bones[i].Parent].Name );

		AddMeshes( builder, skeleton );
		AddAnimations( builder, skeleton, bones );
		AddRagdoll( builder, skeleton, bones );
		return builder.Create();
	}

	void AddMeshes( ModelBuilder builder, NifSkeleton skeleton )
	{
		var materials = new Dictionary<NifMaterial, Material>();
		var worn = new List<(ArmorForm Armor, ArmorAddonForm Addon)>();
		uint covered = 0;

		foreach ( var armor in plugins.ReadOutfit( actor.Outfit ) )
		{
			// What doesn't fit isn't worn.
			var addons = Addons( armor ).Where( Fits ).ToArray();
			if ( addons.Length == 0 || (covered & armor.Slots) != 0 )
				continue;
			covered |= armor.Slots;
			worn.AddRange( addons.Select( x => (armor, x) ) );
		}
		int clothes = worn.Count;
		uint headCovered = worn.Aggregate( covered, ( slots, x ) => slots | x.Addon.Slots );

		if ( plugins.Armors.TryGetValue( actor.Skin != 0 ? actor.Skin : race.Skin, out var skin ) )
		{
			var addons = Addons( skin ).ToArray();
			var fitting = addons.Where( Fits ).ToArray();
			worn.AddRange( (fitting.Length > 0 ? fitting : addons).Select( x => (skin, x) ) );
		}

		for ( int i = 0; i < worn.Count; i++ )
		{
			var (armor, addon) = worn[i];
			uint hidden = 0;
			for ( int j = 0; j < worn.Count; j++ )
			{
				int difference = worn[j].Addon.Priorities[sex] - addon.Priorities[sex];
				if ( worn[j].Armor != armor && (difference > 0 || difference == 0 && j < i) )
					hidden |= worn[j].Addon.Slots;
			}
			if ( addon.Slots == 0 || (addon.Slots & ~hidden) != 0 )
				Add( addon.Models[sex], addon.Skins[sex], hidden );
		}

		Add( plugins.FacePath( actor ), 0, headCovered );

		IEnumerable<ArmorAddonForm> Addons( ArmorForm armor ) => armor.Addons.Where( plugins.ArmorAddons.ContainsKey ).Select( x => plugins.ArmorAddons[x] );
		bool Fits( ArmorAddonForm addon ) => addon.Races.Contains( race.FormId ) || race.ArmorRace != 0 && addon.Races.Contains( race.ArmorRace );

		// Clothes come with the skin that's seen through them, but it's someone else's.
		uint SkinOf( NifMaterial surface )
		{
			if ( surface.Tint != NifTint.Skin || surface.Color?.Replace( '\\', '/' ).Contains( "actors/character/", StringComparison.OrdinalIgnoreCase ) != true )
				return 0;
			var name = surface.Color[(surface.Color.LastIndexOfAny( ['/', '\\'] ) + 1)..];
			if ( name.Contains( "head", StringComparison.OrdinalIgnoreCase ) )
				return 0;
			uint slot = name.Contains( "hand", StringComparison.OrdinalIgnoreCase ) ? HandsSlot : BodySlot;
			return worn.Skip( clothes ).FirstOrDefault( x => (x.Addon.Slots & slot) != 0 ).Addon?.Skins[sex] ?? 0;
		}

		void Add( string path, uint textures, uint hidden )
		{
			if ( path is null || !Host.HasFile( path ) )
				return;

			try
			{
				var file = new NifFile( Host.ReadFile( path ) );
				var shapes = new NifScene( file, skeleton ).Shapes;
				ApplyWeight( path, shapes, skeleton );
				foreach ( var shape in shapes )
				{
					if ( NifMaterial.Read( file, shape ) is not { IsInvisible: false } surface )
						continue;
					AddShape( builder, shape, Customize( surface, textures != 0 ? textures : SkinOf( surface ) ), hidden, materials );
				}
			}
			catch ( Exception ex ) when ( ex is InvalidDataException or EndOfStreamException )
			{
				Log.Warning( $"{Path}: can't read {path}: {ex.Message}" );
			}
		}
	}

	/// <summary>
	/// Meshes for the thinnest and heaviest actors come in pairs.
	/// </summary>
	void ApplyWeight( string path, List<NifShape> shapes, NifSkeleton skeleton )
	{
		if ( !path.EndsWith( "_1.nif" ) || actor.Weight >= 100 )
			return;
		var thinPath = path.Replace( "_1.nif", "_0.nif" );
		if ( !Host.HasFile( thinPath ) )
			return;

		var thin = new NifScene( new NifFile( Host.ReadFile( thinPath ) ), skeleton ).Shapes;
		if ( thin.Count != shapes.Count )
			return;
		for ( int i = 0; i < shapes.Count; i++ )
		{
			var (from, to) = (thin[i].Positions, shapes[i].Positions);
			if ( from.Length != to.Length )
				continue;
			for ( int j = 0; j < to.Length; j++ )
				to[j] = Vector3.Lerp( from[j], to[j], Math.Clamp( actor.Weight / 100, 0, 1 ) );
		}
	}

	NifMaterial Customize( NifMaterial surface, uint textures )
	{
		// Only the skin itself is replaced, not what's worn over it.
		bool isSkin = surface.Tint == NifTint.Skin || surface.Tint == NifTint.Face || race.Skeletons[0]?.Contains( "/character/" ) != true;
		if ( isSkin && plugins.TextureSets.TryGetValue( textures, out var set ) )
			surface = surface with { Color = set[0] ?? surface.Color, Normal = set[1] ?? surface.Normal };
		if ( surface.Tint == NifTint.Skin && actor.HasSkinTint )
			surface = surface with { TintColor = actor.SkinTint };
		return surface;
	}

	void AddShape( ModelBuilder builder, NifShape shape, NifMaterial surface, uint hidden, Dictionary<NifMaterial, Material> materials )
	{
		var indices = shape.Indices;
		if ( hidden != 0 && shape.BodyParts is { } parts )
			indices = indices.Where( ( _, i ) => !IsHidden( parts[i / 3], hidden ) ).ToArray();
		if ( indices.Length == 0 )
			return;

		if ( !materials.TryGetValue( surface, out var material ) )
			materials[surface] = material = ModelLoader.CreateMaterial( Host, surface, $"{Path}_{materials.Count}" );

		var vertices = ModelLoader.BuildVertices( shape, surface ).Select( ( x, i ) => Skin( x, shape.Weights[i] ) ).ToArray();
		var mesh = new Mesh( material ) { Bounds = BBox.FromPoints( vertices.Select( x => x.Position ) ) };
		mesh.CreateVertexBuffer<SkinnedVertex>( vertices.Length, vertices );
		mesh.CreateIndexBuffer( indices.Length, indices );
		builder.AddMesh( mesh );
	}

	static bool IsHidden( int part, uint covered )
	{
		int slot = part >= FirstHeadPart ? part - FirstHeadPart : part - FirstBodyPart;
		return slot is >= 0 and < 32 && (covered >> slot & 1) != 0;
	}

	static SkinnedVertex Skin( ModelLoader.Vertex vertex, (int Bone, float Weight)[] weights )
	{
		Span<byte> bones = [0, 0, 0, 0];
		Span<byte> amounts = [0, 0, 0, 0];
		int left = 255;
		int heaviest = 0;
		for ( int i = 0; i < weights.Length; i++ )
		{
			bones[i] = (byte)weights[i].Bone;
			amounts[i] = (byte)Math.Min( MathF.Round( weights[i].Weight * 255 ), left );
			left -= amounts[i];
			if ( amounts[i] > amounts[heaviest] ) heaviest = i;
		}
		amounts[heaviest] += (byte)left;

		return new SkinnedVertex
		{
			Position = vertex.Position,
			Normal = vertex.Normal,
			Tangent = vertex.Tangent,
			TexCoord = vertex.TexCoord,
			Color = vertex.Color,
			BlendIndices = new Color32( bones[0], bones[1], bones[2], bones[3] ),
			BlendWeights = new Color32( amounts[0], amounts[1], amounts[2], amounts[3] ),
		};
	}

	void AddAnimations( ModelBuilder builder, NifSkeleton skeleton, Transform[] bones )
	{
		if ( clips.Bones is null )
			return;

		var names = new HkxFile( Host.ReadFile( clips.Bones ) ).ReadBones();
		var bind = bones.Select( ( x, i ) => skeleton.Bones[i].Parent < 0 ? x : bones[skeleton.Bones[i].Parent].ToLocal( x ) ).ToArray();

		foreach ( var path in clips.All )
		{
			HkxAnimation animation;
			try
			{
				animation = new HkxAnimation( Host.ReadFile( path ) );
			}
			catch ( InvalidDataException ex )
			{
				Log.Warning( $"{Path}: can't read {path}: {ex.Message}" );
				continue;
			}

			float rate = animation.Duration > 0 && animation.FrameCount > 1 ? (animation.FrameCount - 1) / animation.Duration : FrameRate;
			Add( ActorClips.NameOf( path ), animation, rate, animation.Frames, !clips.Attacks.Contains( path ) );
			if ( path == clips.TurnLeft && clips.TurnRight is null )
				Add( ActorClips.ReverseOf( path ), animation, rate, animation.Frames.Reverse(), true );
		}

		void Add( string name, HkxAnimation animation, float rate, IEnumerable<BonePose[]> frames, bool looping )
		{
			var added = builder.AddAnimation( name, rate ).WithLooping( looping );
			foreach ( var frame in frames )
			{
				var pose = bind.ToArray();
				for ( int track = 0; track < frame.Length; track++ )
				{
					int source = animation.Bones[track];
					int bone = (uint)source < (uint)names.Length ? skeleton.IndexOf( names[source] ) : -1;
					if ( bone < 0 )
						continue;

					var q = frame[track].Rotation;
					var local = new Transform( frame[track].Position * Scale, new Rotation( q.x, q.y, q.z, q.w ) );
					pose[bone] = skeleton.Bones[bone].Parent < 0 ? new Transform( Facing * local.Position, Facing * local.Rotation ) : local;
				}
				added.AddFrame( pose.AsSpan() );
			}
		}
	}

	static void AddRagdoll( ModelBuilder builder, NifSkeleton skeleton, Transform[] bones )
	{
		const float Swing = 40, Twist = 20, DefaultMass = 5;

		var flesh = Surface.FindByName( "flesh" );
		var hitboxes = builder.AddHitboxSet();
		var bodies = new Dictionary<int, int>();
		for ( int i = 0; i < bones.Length; i++ )
		{
			var bone = skeleton.Bones[i];
			if ( bone.Capsules.Count == 0 )
				continue;

			var body = builder.AddBody( bone.Mass > 0 ? bone.Mass : DefaultMass, flesh, bone.Name );
			foreach ( var capsule in bone.Capsules )
			{
				var shape = new Capsule( bones[i].PointToLocal( ToPosition( capsule.A ) ), bones[i].PointToLocal( ToPosition( capsule.B ) ), capsule.Radius * Scale );
				body.AddCapsule( shape );
				var hitbox = hitboxes.AddCapsule( bone.Name, bone.Name, shape ).WithSurface( "flesh" );
				if ( bone.Name.Contains( "Head" ) ) hitbox.AddTag( "head" );
			}

			int parent = bone.Parent;
			while ( parent >= 0 && !bodies.ContainsKey( parent ) )
				parent = skeleton.Bones[parent].Parent;
			if ( parent >= 0 )
			{
				builder.AddBallJoint( bodies[parent], bodies.Count, bones[parent].ToLocal( bones[i] ), Transform.Zero )
					.WithSwingLimit( Swing ).WithTwistLimit( -Twist, Twist );
			}
			bodies[i] = bodies.Count;
		}
	}
}
