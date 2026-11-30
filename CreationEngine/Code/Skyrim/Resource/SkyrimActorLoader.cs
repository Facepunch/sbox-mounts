using CreationEngine.Formats;

namespace CreationEngine;

/// <summary>
/// Puts an actor together out of its body, what it wears and its face.
/// </summary>
public sealed class SkyrimActorLoader( SkyrimPlugins plugins, ActorForm actor, RaceForm race, string skeletonPath, SkyrimClips clips, SkyrimArmedClips armed ) : ActorLoader
{
	const int FirstBodyPart = 30, FirstHeadPart = 130;
	const uint BodySlot = 1 << 2, HandsSlot = 1 << 3;
	const float DefaultFrameRate = 30;

	readonly int sex = actor.IsFemale ? 1 : 0;

	protected override NifSkeleton ReadSkeleton() => new( Host.OpenNif( skeletonPath ) );

	protected override void AddMeshes( ModelBuilder builder, NifSkeleton skeleton )
	{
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
		uint SkinOf( SkyrimMaterial surface )
		{
			if ( surface.Tint != SkyrimTint.Skin || surface.Color?.Replace( '\\', '/' ).Contains( "actors/character/", StringComparison.OrdinalIgnoreCase ) != true )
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
				var file = Host.OpenNif( path );
				var shapes = new NifScene( file, skeleton ).Shapes;
				ApplyWeight( path, shapes, skeleton );
				foreach ( var shape in shapes )
				{
					if ( file.Format.ReadMaterial( file, shape ) is not SkyrimMaterial { IsInvisible: false } surface )
						continue;

					var indices = shape.Indices;
					if ( hidden != 0 && shape.BodyParts is { } parts )
						indices = indices.Where( ( _, i ) => !IsHidden( parts[i / 3], hidden ) ).ToArray();
					AddShape( builder, shape, indices, Customize( surface, textures != 0 ? textures : SkinOf( surface ) ) );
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

		var thin = new NifScene( Host.OpenNif( thinPath ), skeleton ).Shapes;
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

	SkyrimMaterial Customize( SkyrimMaterial surface, uint textures )
	{
		// Only the skin itself is replaced, not what's worn over it.
		bool isSkin = surface.Tint == SkyrimTint.Skin || surface.Tint == SkyrimTint.Face || race.Skeletons[0]?.Contains( "/character/" ) != true;
		if ( isSkin && plugins.TextureSets.TryGetValue( textures, out var set ) )
		{
			surface = surface with
			{
				Color = set[0] ?? surface.Color,
				Normal = set[1] ?? surface.Normal,
				Glow = set[2] ?? surface.Glow,
				Detail = surface.Detail is null ? null : set[3] ?? surface.Detail,
				Specular = set[4] ?? surface.Specular
			};
		}
		if ( surface.Tint == SkyrimTint.Skin && actor.HasSkinTint )
			surface = surface with { TintColor = actor.SkinTint };
		return surface;
	}

	static bool IsHidden( int part, uint covered )
	{
		int slot = part >= FirstHeadPart ? part - FirstHeadPart : part - FirstBodyPart;
		return slot is >= 0 and < 32 && (covered >> slot & 1) != 0;
	}

	protected override IEnumerable<ActorAnimation> ReadAnimations()
	{
		if ( clips.Bones is null )
			yield break;

		var names = new HkxFile( Host.ReadFile( clips.Bones ) ).ReadBones();
		foreach ( var path in clips.All.Concat( armed?.All ?? [] ).Distinct() )
		{
			bool isAttack = clips.Attacks.Contains( path ) || armed?.Attacks.Contains( path ) == true;
			if ( ReadAnimation( Host, path, names, !isAttack ) is not { } animation )
				continue;

			yield return animation;
			if ( path == clips.TurnLeft && clips.TurnRight is null )
				yield return animation with { Name = SkyrimClips.ReverseOf( path ), Looping = true, Frames = Enumerable.Reverse( animation.Frames.ToArray() ) };
		}
	}

	/// <summary>
	/// Read an animation, or give null if it can't be.
	/// </summary>
	/// <param name="host">What has the animation.</param>
	/// <param name="path">Its path.</param>
	/// <param name="names">The names of the bones that it moves.</param>
	/// <param name="looping">Whether it starts over once it ends.</param>
	internal static ActorAnimation ReadAnimation( CreationMount host, string path, string[] names, bool looping )
	{
		try
		{
			var animation = new HkxAnimation( host.ReadFile( path ) );
			float rate = animation.Duration > 0 && animation.FrameCount > 1 ? (animation.FrameCount - 1) / animation.Duration : DefaultFrameRate;
			var bones = animation.Bones.Select( x => (uint)x < (uint)names.Length ? names[x] : null ).ToArray();
			return new ActorAnimation( SkyrimClips.NameOf( path ), rate, looping, bones, animation.Frames );
		}
		catch ( InvalidDataException ex )
		{
			Log.Warning( $"Can't read {path}: {ex.Message}" );
			return null;
		}
	}
}
