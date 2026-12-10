using System;
using System.Text;
using SithEngine.Sith;

namespace SithEngine;

public abstract class SithMount : BaseGameMount
{
	public abstract long AppId { get; }
	public override long? SteamAppId => AppId;

	/// <summary>Core file used to confirm the game's assets are present.</summary>
	protected abstract string RequiredFile { get; }

	/// <summary>Ordered .GOB archives to index (earlier entries are overridden by later ones).</summary>
	protected abstract IReadOnlyList<string> ArchivePaths { get; }

	/// <summary>Default colormap name used for standalone textures and .3DO models.</summary>
	protected virtual string DefaultColormapName => "01narsh.cmp";

	/// <summary>S&box units per 1 JKU (1 JKU = 10 meters, 40 S&box units = 1 meter).</summary>
	public virtual float UnitScale => 400f;

	internal BaseFileSystem FileSystem { get; private set; }
	internal GobStack Archives { get; private set; }
	internal CmpPalette DefaultPalette { get; private set; }
	internal ActorTemplateCatalog Templates { get; private set; }

	private readonly Dictionary<string, string> _materialUrls = new( StringComparer.OrdinalIgnoreCase );
	private readonly Dictionary<string, string> _modelUrls = new( StringComparer.OrdinalIgnoreCase );
	private readonly Dictionary<string, string> _soundUrls = new( StringComparer.OrdinalIgnoreCase );
	private readonly Dictionary<string, float> _soundDurations = new( StringComparer.OrdinalIgnoreCase );
	private readonly Dictionary<string, SoundFile> _loopingSounds = new( StringComparer.OrdinalIgnoreCase );
	private readonly Dictionary<int, string> _musicTrackUrls = new();
	private readonly Dictionary<string, SndClassFile> _soundClasses = new( StringComparer.OrdinalIgnoreCase );
	private readonly Dictionary<string, AiFile> _aiFiles = new( StringComparer.OrdinalIgnoreCase );
	private readonly Dictionary<string, Model3do> _model3doCache = new( StringComparer.OrdinalIgnoreCase );
	private readonly Dictionary<string, Vector3> _rhandPivotOffsets = new( StringComparer.OrdinalIgnoreCase );
	private readonly Dictionary<string, (int Width, int Height)> _matDimensions = new( StringComparer.OrdinalIgnoreCase );
	private readonly Dictionary<string, MatFile> _matFileCache = new( StringComparer.OrdinalIgnoreCase );
	private readonly Dictionary<string, SprFile> _sprFiles = new( StringComparer.OrdinalIgnoreCase );
	private readonly Dictionary<string, string> _spriteUrls = new( StringComparer.OrdinalIgnoreCase );
	private readonly Dictionary<string, CmpPalette> _levelPalettes = new( StringComparer.OrdinalIgnoreCase );
	private readonly Dictionary<string, List<string>> _modelPuppets = new( StringComparer.OrdinalIgnoreCase );
	private readonly Dictionary<string, PupFile> _pupCache = new( StringComparer.OrdinalIgnoreCase );
	private readonly Dictionary<string, KeyFile> _keyCache = new( StringComparer.OrdinalIgnoreCase );
	private readonly object _animCacheLock = new();
	private UniStrings _mapTitles;
	private UniStrings _jkStrings;

	private static IReadOnlyList<SithWeaponDef> DefaultWeapons =>
	[
		new( "fists", "Fists", typeof( SithFists ), "fistg.3do" ),
		new( "bryar_pistol", "Bryar Pistol", typeof( SithBryarPistol ), "bryp.3do" ),
		new( "stormtrooper_rifle", "Stormtrooper Rifle", typeof( SithStormtrooperRifle ), "strp.3do" ),
		new( "thermal_detonator", "Thermal Detonator", typeof( SithThermalDetonator ), "detp.3do" ),
		new( "bowcaster", "Wookiee Bowcaster", typeof( SithBowcaster ), "bowp.3do" ),
		new( "imperial_repeater", "Imperial Repeater", typeof( SithRepeater ), "rptp.3do" ),
		new( "rail_detonator", "Rail Detonator", typeof( SithRailDetonator ), "rldp.3do" ),
		new( "sequencer_charge", "Sequencer Charge", typeof( SithSequencerCharge ), "seqp.3do" ),
		new( "concussion_rifle", "Concussion Rifle", typeof( SithConcussionRifle ), "conp.3do" ),
		new( "lightsaber", "Lightsaber", typeof( SithLightsaber ), "sabp.3do" ),
	];

	public string Url( string path, string extension = null )
	{
		return extension is null ? $"mount://{Ident}/{path}" : $"mount://{Ident}/{path}.{extension}";
	}

	internal string FindMaterialUrl( string matName )
	{
		if ( !TryResolveMaterialEntry( matName, out var entry ) )
			return null;

		return _materialUrls.GetValueOrDefault( entry.InternalPath );
	}

	internal string FindModelUrl( string modelName )
	{
		if ( Archives is null || string.IsNullOrWhiteSpace( modelName ) )
			return null;

		return Archives.TryFindByName( modelName, out var entry, "3do" )
			? _modelUrls.GetValueOrDefault( entry.InternalPath )
			: null;
	}

	internal string FindSoundUrl( string wavName )
	{
		if ( Archives is null || string.IsNullOrWhiteSpace( wavName ) )
			return null;

		return Archives.TryFindByName( wavName, out var entry, "sound", "voice" )
			? _soundUrls.GetValueOrDefault( entry.InternalPath )
			: null;
	}

	/// <summary>Synchronously parses RIFF/WAVE header duration without touching async native SoundFile handles.</summary>
	internal float GetSoundDurationSeconds( string wavName, float fallback = 1.4f )
	{
		if ( Archives is null || string.IsNullOrWhiteSpace( wavName ) )
			return fallback;

		if ( !Archives.TryFindByName( wavName, out var entry, "sound", "voice" ) )
			return fallback;

		lock ( _animCacheLock )
		{
			if ( _soundDurations.TryGetValue( entry.InternalPath, out float cached ) )
				return cached;
		}

		float duration = fallback;
		try
		{
			var bytes = entry.ReadBytes();
			if ( bytes.Length >= 44 &&
				bytes[0] == 'R' && bytes[1] == 'I' && bytes[2] == 'F' && bytes[3] == 'F' &&
				bytes[8] == 'W' && bytes[9] == 'A' && bytes[10] == 'V' && bytes[11] == 'E' )
			{
				uint byteRate = 0;
				uint dataSize = 0;
				int pos = 12;
				while ( pos + 8 <= bytes.Length )
				{
					uint chunkId = BitConverter.ToUInt32( bytes, pos );
					uint chunkSize = BitConverter.ToUInt32( bytes, pos + 4 );
					int dataStart = pos + 8;

					// "fmt " = 0x20746D66, "data" = 0x61746164 (little-endian)
					if ( chunkId == 0x20746D66u && dataStart + 12 <= bytes.Length )
						byteRate = BitConverter.ToUInt32( bytes, dataStart + 8 );
					else if ( chunkId == 0x61746164u )
						dataSize = chunkSize;

					int next = dataStart + (int)chunkSize + ((int)chunkSize & 1);
					if ( next <= pos )
						break;
					pos = next;
				}

				if ( byteRate > 0 && dataSize > 0 )
					duration = Math.Clamp( (float)dataSize / byteRate, 0.25f, 8f );
			}
		}
		catch
		{
			duration = fallback;
		}

		lock ( _animCacheLock )
		{
			_soundDurations[entry.InternalPath] = duration;
		}
		return duration;
	}

	internal SoundFile LoadLoopingSound( string wavName )
	{
		if ( Archives is null || string.IsNullOrWhiteSpace( wavName ) || Application.IsDedicatedServer )
			return null;

		if ( !Archives.TryFindByName( wavName, out var entry, "sound", "voice" ) )
			return null;

		if ( _loopingSounds.TryGetValue( entry.InternalPath, out var cached ) && cached is { IsValid: true } )
			return cached;

		var file = SoundFile.FromWav(
			$"sith_loop/{entry.InternalPath}",
			entry.ReadBytes(),
			new SoundFile.LoadOptions { Loop = true } );
		if ( file is not null )
			_loopingSounds[entry.InternalPath] = file;
		return file;
	}

	internal string FindMusicUrl( int trackNumber )
	{
		return _musicTrackUrls.GetValueOrDefault( trackNumber );
	}

	internal string GetMapTitle( GobEntry jklEntry )
	{
		var key = Path.GetFileNameWithoutExtension( jklEntry.FileName );
		return _mapTitles?.Get( key );
	}

	internal string GetUiString( string key ) => _jkStrings?.Get( key );

	internal IReadOnlyList<ModelsDatEntry> LoadMpModels()
	{
		if ( Archives is null || !Archives.TryFindByName( "models.dat", out var entry, "misc" ) )
			return [];

		return ModelsDatFile.Parse( entry.ReadBytes(), entry.InternalPath ).Entries;
	}

	internal IReadOnlyList<(string ClipName, string KeyFileName, bool Loop)> GetExtraPuppetAnimationsForModel( string modelFileName, int hierarchyNodeCount )
	{
		if ( string.IsNullOrWhiteSpace( modelFileName ) || hierarchyNodeCount != 18 )
			return [];

		var stem = Path.GetFileNameWithoutExtension( modelFileName );
		if ( !stem.StartsWith( "ky", StringComparison.OrdinalIgnoreCase ) )
			return [];

		return
		[
			("m2_strafeleft", "kystrfl1.key", true),
			("m2_straferight", "kystrfr1.key", true),
			("saber_stand1", "kysnap1.key", false),
			("saber_stand2", "kysnap2.key", false),
			("saber_quick1", "kysabrf1.key", false),
			("saber_quick2", "kysabrf2.key", false),
			("saber_right", "kysabrr1.key", false),
			("saber_left", "kysabrl1.key", false),
			("saber_back1", "kysabrb1.key", false),
			("saber_back2", "kysabrb2.key", false),
			("saber_heavy", "kycharge.key", false),
			("saber_block0", "kyblock0.key", false),
			("saber_block1", "kyblock1.key", false),
			("saber_block2", "kyblock2.key", false),
		];
	}

	internal bool FindSprite( string sprName, out SprFile spr, out string spriteUrl )
	{
		spr = null;
		spriteUrl = null;
		if ( string.IsNullOrWhiteSpace( sprName ) )
			return false;

		var key = Path.GetFileName( sprName );
		return _sprFiles.TryGetValue( key, out spr ) && _spriteUrls.TryGetValue( key, out spriteUrl );
	}

	internal MatFile TryLoadMatFile( GobEntry entry, CmpPalette palette )
	{
		if ( entry is null )
			return null;

		lock ( _animCacheLock )
		{
			if ( _matFileCache.TryGetValue( entry.InternalPath, out var cached ) )
				return cached;
		}

		var parsed = MatFile.Parse( entry.ReadBytes(), palette ?? DefaultPalette, entry.InternalPath );
		lock ( _animCacheLock )
		{
			_matFileCache[entry.InternalPath] = parsed;
		}
		return parsed;
	}

	internal IReadOnlyList<(string ClipName, string KeyFileName, bool Loop, bool HoldLastFrameOnly)> GetPovAnimationsForModel( string modelFileName )
	{
		if ( string.IsNullOrWhiteSpace( modelFileName ) )
			return [];

		return Path.GetFileName( modelFileName ).ToLowerInvariant() switch
		{
			"fistv.3do" =>
			[
				("mount", "fistvmnt.key", false, false),
				("idle", "fistvmnt.key", true, true),
				("fire_left", "fistvl.key", false, false),
				("fire_right", "fistvr.key", false, false),
				("dismount", "fistvdis.key", false, false),
			],
			"bryv.3do" =>
			[
				("mount", "bryvmnt.key", false, false),
				("idle", "bryvmnt.key", true, true),
				("fire", "bryvpst1.key", false, false),
				("dismount", "bryvdis.key", false, false),
			],
			"strv.3do" =>
			[
				("mount", "strvmnt.key", false, false),
				("idle", "strvmnt.key", true, true),
				("fire", "strvpst1.key", false, false),
				("dismount", "strvdis.key", false, false),
			],
			"bowv.3do" =>
			[
				("mount", "bowvmnt.key", false, false),
				("idle", "bowvmnt.key", true, true),
				("fire", "bowvpst1.key", false, false),
				("dismount", "bowvdis.key", false, false),
			],
			"rptv.3do" =>
			[
				("mount", "rptvmnt.key", false, false),
				("idle", "rptvmnt.key", true, true),
				("fire", "rptvpst1.key", false, false),
				("dismount", "rptvdis.key", false, false),
			],
			"rldv.3do" =>
			[
				("mount", "rldvmnt.key", false, false),
				("idle", "rldvmnt.key", true, true),
				("fire", "rldvpst1.key", false, false),
				("dismount", "rldvdis.key", false, false),
			],
			"conv.3do" =>
			[
				("mount", "convmnt.key", false, false),
				("idle", "convmnt.key", true, true),
				("fire", "convpst1.key", false, false),
				("dismount", "convdis.key", false, false),
			],
			"detv.3do" =>
			[
				("mount", "detvmnt.key", false, false),
				("idle", "detvmnt.key", true, true),
				("prethrow", "detvpre1.key", false, false),
				("prethrow_hold", "detvpre1.key", true, true),
				("fire", "detvpst1.key", false, false),
				("dismount", "detvdis.key", false, false),
			],
			"seqv.3do" =>
			[
				("mount", "seqvmnt.key", false, false),
				("idle", "seqvmnt.key", true, true),
				("fire", "seqvpst1.key", false, false),
				("dismount", "seqvdis.key", false, false),
			],
			"sabv.3do" =>
			[
				("mount", "sabvmnt.key", false, false),
				("idle", "sabvhold.key", true, false),
				("dismount", "sabvdis.key", false, false),
				("slash_stand1", "sabvsnp1.key", false, false),
				("slash_stand2", "sabvsnp2.key", false, false),
				("slash_quick1", "sabvf1.key", false, false),
				("slash_quick2", "sabvf2.key", false, false),
				("slash_right", "sabvr1.key", false, false),
				("slash_left", "sabvl1.key", false, false),
				("slash_back1", "sabvb1.key", false, false),
				("slash_back2", "sabvb2.key", false, false),
				("slash_heavy", "sabvch.key", false, false),
				("block0", "sabvblk0.key", false, false),
				("block1", "sabvblk1.key", false, false),
				("block2", "sabvblk2.key", false, false),
			],
			"rld0.3do" =>
			[
				("clamps", "rld0anim.key", false, false),
			],
			_ => []
		};
	}

	internal SndClassFile FindSoundClass( string sndName )
	{
		if ( Archives is null || string.IsNullOrWhiteSpace( sndName ) )
			return null;

		if ( _soundClasses.TryGetValue( sndName, out var cached ) )
			return cached;

		if ( !Archives.TryFindByName( sndName, out var entry, "misc/snd", "snd" ) )
			return null;

		var parsed = SndClassFile.Parse( entry.ReadBytes(), entry.InternalPath );
		_soundClasses[sndName] = parsed;
		return parsed;
	}

	internal AiFile FindAiFile( string aiName, int difficulty = 1 )
	{
		if ( Archives is null || string.IsNullOrWhiteSpace( aiName ) )
			return null;

		int clampedDiff = Math.Clamp( difficulty, 0, 2 );
		string cacheKey = $"{aiName}|{clampedDiff}";
		if ( _aiFiles.TryGetValue( cacheKey, out var cached ) )
			return cached;

		GobEntry entry = null;
		if ( clampedDiff != 1 )
		{
			string diffName = $"{aiName}{clampedDiff}";
			Archives.TryFindByName( diffName, out entry, "misc/ai", "ai" );
		}

		if ( entry is null && !Archives.TryFindByName( aiName, out entry, "misc/ai", "ai" ) )
			Archives.TryFindByName( "default.ai", out entry, "misc/ai", "ai" );

		if ( entry is null )
			return null;

		var parsed = AiFile.Parse( entry.ReadBytes(), entry.InternalPath );
		_aiFiles[cacheKey] = parsed;
		return parsed;
	}

	internal Model3do TryLoadModel3do( string modelName )
	{
		if ( Archives is null || string.IsNullOrWhiteSpace( modelName ) )
			return null;

		lock ( _animCacheLock )
		{
			if ( _model3doCache.TryGetValue( modelName, out var cached ) )
				return cached;
		}

		if ( !Archives.TryFindByName( modelName, out var entry, "3do" ) )
			return null;

		var parsed = Model3do.Parse( entry.ReadBytes(), entry.InternalPath );
		lock ( _animCacheLock )
		{
			_model3doCache[modelName] = parsed;
		}
		return parsed;
	}

	internal Vector3 GetRightHandPivotOffset( string model3doName = "ky.3do" )
	{
		var key = string.IsNullOrWhiteSpace( model3doName ) ? "ky.3do" : model3doName;
		lock ( _animCacheLock )
		{
			if ( _rhandPivotOffsets.TryGetValue( key, out var cached ) )
				return cached;
		}

		// OpenJKDF2 rdThing_AccumulateMatrices applies node.Pivot when placing k_rhand meshes and attached guns.
		var pivotSith = new Vector3( -0.002488f, 0.009120f, -0.005542f );
		var model3do = TryLoadModel3do( key ) ?? TryLoadModel3do( "ky.3do" );
		if ( model3do is not null )
		{
			foreach ( var node in model3do.HierarchyNodes )
			{
				if ( node is not null && node.Name.Equals( "k_rhand", StringComparison.OrdinalIgnoreCase ) )
				{
					pivotSith = node.Pivot;
					break;
				}
			}
		}

		var offset = ToSboxPoint( pivotSith, UnitScale );
		lock ( _animCacheLock )
		{
			_rhandPivotOffsets[key] = offset;
		}
		return offset;
	}

	internal static bool StepTransformTowards( GameObject go, Transform target, float maxStep )
	{
		var delta = target.Position - go.WorldPosition;
		float dist = delta.Length;
		if ( dist <= maxStep )
		{
			go.WorldPosition = target.Position;
			go.WorldRotation = target.Rotation;
			return true;
		}

		go.WorldPosition += (delta / dist) * maxStep;
		float frac = Math.Clamp( maxStep / MathF.Max( dist, 0.001f ), 0f, 1f );
		go.WorldRotation = Rotation.Slerp( go.WorldRotation, target.Rotation, frac );
		return false;
	}

	internal static SoundHandle PlaySoundAtPosition( string soundUrl, Vector3 position, float volume = 1f )
	{
		if ( string.IsNullOrWhiteSpace( soundUrl ) )
			return null;

		return PlaySoundAtPosition( SoundFile.Load( soundUrl ), position, volume );
	}

	internal static SoundHandle PlaySoundAtPosition( SoundFile file, Vector3 position, float volume = 1f )
	{
		if ( file is null )
			return null;

		var handle = Sound.PlayFile( file, Math.Clamp( volume, 0f, 1f ) );
		if ( handle.IsValid() )
			handle.Position = position;
		return handle;
	}

	internal static void MaintainLoopAtPosition( ref SoundHandle handle, SoundFile file, Vector3 position, float volume = 1f )
	{
		if ( file is null )
			return;

		if ( handle is null || !handle.IsValid() || handle.IsStopped )
			handle = PlaySoundAtPosition( file, position, volume );
		else
			handle.Position = position;
	}

	internal static SoundHandle PlaySoundOnEntity(
		string soundUrl,
		GameObject entity,
		float volume = 1f,
		bool isLocalPlayer = false,
		bool isFirstPerson = false,
		float minDistance = 200f,
		float maxDistance = 1000f,
		Vector3 localOffset = default )
	{
		if ( string.IsNullOrWhiteSpace( soundUrl ) )
			return null;

		return PlaySoundOnEntity( SoundFile.Load( soundUrl ), entity, volume, isLocalPlayer, isFirstPerson, minDistance, maxDistance, localOffset );
	}

	internal static SoundHandle PlaySoundOnEntity(
		SoundFile file,
		GameObject entity,
		float volume = 1f,
		bool isLocalPlayer = false,
		bool isFirstPerson = false,
		float minDistance = 200f,
		float maxDistance = 1000f,
		Vector3 localOffset = default )
	{
		if ( file is null )
			return null;

		if ( !entity.IsValid() )
			return PlaySoundAtPosition( file, Vector3.Zero, volume );

		var handle = Sound.PlayFile( file, Math.Clamp( volume, 0f, 1f ) );
		if ( handle.IsValid() )
			ConfigureEntitySoundHandle( handle, entity, volume, isLocalPlayer, isFirstPerson, minDistance, maxDistance, localOffset );
		return handle;
	}

	internal static void MaintainLoopOnEntity(
		ref SoundHandle handle,
		SoundFile file,
		GameObject entity,
		float volume = 1f,
		bool isLocalPlayer = false,
		bool isFirstPerson = false,
		float minDistance = 200f,
		float maxDistance = 1000f,
		Vector3 localOffset = default )
	{
		if ( file is null || !entity.IsValid() )
			return;

		if ( handle is null || !handle.IsValid() || handle.IsStopped )
			handle = PlaySoundOnEntity( file, entity, volume, isLocalPlayer, isFirstPerson, minDistance, maxDistance, localOffset );
		else
			ConfigureEntitySoundHandle( handle, entity, volume, isLocalPlayer, isFirstPerson, minDistance, maxDistance, localOffset );
	}

	private static void ConfigureEntitySoundHandle(
		SoundHandle handle,
		GameObject entity,
		float volume,
		bool isLocalPlayer,
		bool isFirstPerson,
		float minDistance,
		float maxDistance,
		Vector3 localOffset )
	{
		handle.Parent = entity;
		handle.FollowParent = true;

		if ( isLocalPlayer && isFirstPerson )
		{
			handle.LocalTransform = Transform.Zero;
			handle.SpacialBlend = 0f;
			handle.DistanceAttenuation = false;
			handle.OcclusionEnabled = false;
			handle.AirAbsorption = false;
			handle.DopplerScale = 0f;
			handle.Volume = Math.Clamp( volume, 0f, 1f );
		}
		else if ( isLocalPlayer )
		{
			handle.LocalTransform = new Transform( localOffset );
			handle.SpacialBlend = 0.25f;
			handle.DistanceAttenuation = false;
			handle.OcclusionEnabled = false;
			handle.AirAbsorption = false;
			handle.DopplerScale = 0f;

			float camDist = entity.Scene?.Camera is { IsValid: true } cam
				? cam.WorldPosition.Distance( entity.WorldPosition + localOffset )
				: 100f;
			float tpScale = Math.Clamp( 1f - MathF.Max( 0f, camDist - 32f ) / 600f, 0.65f, 0.94f );
			handle.Volume = Math.Clamp( volume * tpScale, 0f, 1f );
		}
		else
		{
			handle.LocalTransform = new Transform( localOffset );
			handle.SpacialBlend = 1f;
			handle.DistanceAttenuation = true;
			handle.OcclusionEnabled = true;
			handle.AirAbsorption = true;
			handle.DopplerScale = 1f;
			if ( minDistance > 0f ) handle.MinDistance = minDistance;
			if ( maxDistance > 0f ) handle.Distance = maxDistance;
			handle.Volume = Math.Clamp( volume, 0f, 1f );
		}
	}

	internal static void StopSoundHandle( ref SoundHandle handle, float fadeOut = 0.05f )
	{
		if ( handle is not null && handle.IsValid() )
			handle.Stop( fadeOut );
		handle = null;
	}

	internal static Vector3 ComputeNewellNormal( ReadOnlySpan<Vector3> pts )
	{
		Vector3 normal = Vector3.Zero;
		for ( int i = 0; i < pts.Length; i++ )
		{
			var curr = pts[i];
			var next = pts[(i + 1) % pts.Length];
			normal.x += (curr.y - next.y) * (curr.z + next.z);
			normal.y += (curr.z - next.z) * (curr.x + next.x);
			normal.z += (curr.x - next.x) * (curr.y + next.y);
		}
		return normal;
	}

	internal static Vector3 ToSboxPoint( Vector3 sith, float scale ) => new( sith.y * scale, -sith.x * scale, sith.z * scale );

	internal static Vector3 ToSboxDirection( Vector3 sith ) => new( sith.y, -sith.x, sith.z );

	internal static Transform ToSboxTransform( in SithMatrix34 m, float scale )
	{
		var forward = ToSboxDirection( m.LVec );
		var up = ToSboxDirection( m.UVec );
		var rot = (forward.LengthSquared > 1e-6f && up.LengthSquared > 1e-6f)
			? Rotation.LookAt( forward.Normal, up.Normal )
			: Rotation.Identity;

		return new Transform( ToSboxPoint( m.Scale, scale ), rot );
	}

	internal static Vector3 ComputeTangent( Vector3 p0, Vector3 p1, Vector3 p2, Vector2 uv0, Vector2 uv1, Vector2 uv2, Vector3 fallbackNormal )
	{
		var e1 = p1 - p0;
		var e2 = p2 - p0;
		var d1 = uv1 - uv0;
		var d2 = uv2 - uv0;
		float det = d1.x * d2.y - d2.x * d1.y;
		if ( MathF.Abs( det ) > 1e-8f )
		{
			var t = (e1 * d2.y - e2 * d1.y) / det;
			if ( t.LengthSquared > 1e-8f )
				return t.Normal;
		}

		var ortho = MathF.Abs( fallbackNormal.z ) < 0.9f ? Vector3.Up : Vector3.Forward;
		var cross = Vector3.Cross( ortho, fallbackNormal );
		return cross.LengthSquared > 1e-8f ? cross.Normal : Vector3.Right;
	}

	internal KeyFile TryLoadKeyframe( string keyName )
	{
		if ( Archives is null || string.IsNullOrWhiteSpace( keyName ) )
			return null;

		lock ( _animCacheLock )
		{
			if ( _keyCache.TryGetValue( keyName, out var cached ) )
				return cached;
		}

		if ( !Archives.TryFindByName( keyName, out var entry, "3do/key", "key" ) )
			return null;

		var key = KeyFile.Parse( entry.ReadBytes(), entry.InternalPath );
		lock ( _animCacheLock )
		{
			_keyCache[keyName] = key;
		}
		return key;
	}

	internal IReadOnlyList<PupFile> GetPuppetsForModel( string modelFileName, int hierarchyNodeCount )
	{
		if ( Archives is null || string.IsNullOrWhiteSpace( modelFileName ) || hierarchyNodeCount <= 0 )
			return [];

		var fileName = Path.GetFileName( modelFileName );
		var result = new List<PupFile>();

		if ( _modelPuppets.TryGetValue( fileName, out var mappedPups ) )
		{
			foreach ( var pupName in mappedPups )
			{
				if ( TryLoadPuppet( pupName ) is { } pup )
					result.Add( pup );
			}
			return result;
		}

		var stem = Path.GetFileNameWithoutExtension( fileName );
		if ( !string.IsNullOrEmpty( stem ) && TryLoadPuppet( $"{stem}.pup" ) is { } exactPup )
		{
			result.Add( exactPup );
			return result;
		}

		if ( stem.Length >= 2 && TryLoadPuppet( $"{stem[..2]}.pup" ) is { } prefixPup )
		{
			foreach ( var sub in prefixPup.Submodes )
			{
				if ( TryLoadKeyframe( sub.KeyframeName ) is { } key )
				{
					if ( key.JointCount == hierarchyNodeCount )
						result.Add( prefixPup );
					break;
				}
			}
		}

		return result;
	}

	internal string ResolveClipKeyFileName( string model3doName, string clipName, string puppetName = null, int hierarchyNodeCount = 18 )
	{
		if ( string.IsNullOrWhiteSpace( clipName ) )
			return null;

		var modelName = string.IsNullOrWhiteSpace( model3doName ) ? "ky.3do" : Path.GetFileName( model3doName );
		foreach ( var extra in GetExtraPuppetAnimationsForModel( modelName, hierarchyNodeCount ) )
		{
			if ( extra.ClipName.Equals( clipName, StringComparison.OrdinalIgnoreCase ) )
				return extra.KeyFileName;
		}

		if ( !string.IsNullOrWhiteSpace( puppetName ) && TryLoadPuppet( puppetName ) is { } explicitPup )
		{
			if ( TryResolveClipFromPuppet( explicitPup, clipName ) is { } explicitKey )
				return explicitKey;
		}

		foreach ( var pup in GetPuppetsForModel( modelName, hierarchyNodeCount ) )
		{
			if ( TryResolveClipFromPuppet( pup, clipName ) is { } keyName )
				return keyName;
		}

		return null;
	}

	private static string TryResolveClipFromPuppet( PupFile pup, string clipName )
	{
		foreach ( var sub in pup.Submodes )
		{
			var subClip = sub.Mode == 0 ? sub.Submode : $"m{sub.Mode}_{sub.Submode}";
			if ( subClip.Equals( clipName, StringComparison.OrdinalIgnoreCase ) )
				return sub.KeyframeName;
		}

		// Handle basedon inheritance for prefixed clips like m1_hit or m1_death.
		if ( clipName.Length > 3 && (clipName[0] == 'm' || clipName[0] == 'M') && clipName[2] == '_' &&
			int.TryParse( clipName[1..2], out int mode ) )
		{
			var submode = clipName[3..];
			if ( pup.TryResolveSubmode( mode, submode, out var resolved ) )
				return resolved.KeyframeName;
		}

		return null;
	}

	internal PupFile TryLoadPuppet( string pupName )
	{
		if ( Archives is null || string.IsNullOrWhiteSpace( pupName ) )
			return null;

		lock ( _animCacheLock )
		{
			if ( _pupCache.TryGetValue( pupName, out var cached ) )
				return cached;
		}

		if ( !Archives.TryFindByName( pupName, out var entry, "misc/pup", "pup" ) )
			return null;

		var pup = PupFile.Parse( entry.ReadBytes(), entry.InternalPath );
		lock ( _animCacheLock )
		{
			_pupCache[pupName] = pup;
		}
		return pup;
	}

	internal bool TryResolveMaterialEntry( string matName, out GobEntry entry )
	{
		entry = null;
		if ( Archives is null || string.IsNullOrWhiteSpace( matName ) )
			return false;

		return Archives.TryFindByName( matName, out entry, "3do/mat", "mat" );
	}

	internal (int Width, int Height) GetMaterialDimensions( string matName )
	{
		if ( !TryResolveMaterialEntry( matName, out var entry ) )
			return (64, 64);

		if ( _matDimensions.TryGetValue( entry.InternalPath, out var dims ) )
			return dims;

		var bytes = entry.ReadBytes();
		if ( MatFile.TryReadDimensions( bytes, out int width, out int height ) )
		{
			dims = (width, height);
		}
		else
		{
			dims = (64, 64);
		}

		_matDimensions[entry.InternalPath] = dims;
		return dims;
	}

	protected override void Initialize( InitializeContext context )
	{
		if ( !context.IsAppInstalled( AppId ) )
			return;

		FileSystem = context.GetFileSystem( AppId );
		IsInstalled = FileSystem is not null && FileSystem.FileExists( RequiredFile );
	}

	protected override Task Mount( MountContext context )
	{
		ReleaseArchives();

		var stack = new GobStack();
		foreach ( var archivePath in ArchivePaths )
		{
			if ( !FileSystem.FileExists( archivePath ) )
			{
				Log.Trace( $"{Title}: {archivePath} not found, skipping." );
				continue;
			}

			try
			{
				var stream = FileSystem.OpenRead( archivePath );
				var gob = new GobFile( archivePath, stream );
				stack.AddArchive( gob );
			}
			catch ( Exception e ) when ( e is IOException or InvalidDataException )
			{
				context.AddError( $"Failed to mount {archivePath}: {e.Message}" );
			}
		}

		if ( stack.Entries.Count == 0 )
		{
			stack.Dispose();
			IsMounted = false;
			return Task.CompletedTask;
		}

		Archives = stack;
		LoadPalettes();
		LoadMapTitles();
		LoadUiStrings();
		BuildModelPuppetIndex();

		foreach ( var entry in Archives.Entries )
		{
			var ext = Path.GetExtension( entry.InternalPath );
			var displayPath = Path.ChangeExtension( entry.InternalPath, null );

			if ( ext.Equals( ".mat", StringComparison.OrdinalIgnoreCase ) )
			{
				var palette = ResolvePaletteForMaterial( entry );
				var texLoader = new MatTextureLoader( entry, palette );
				context.Add( ResourceType.Texture, displayPath, texLoader );

				var matLoader = new MatMaterialLoader( texLoader.Path );
				context.Add( ResourceType.Material, displayPath, matLoader );
				_materialUrls[entry.InternalPath] = matLoader.Path;
			}
			else if ( ext.Equals( ".3do", StringComparison.OrdinalIgnoreCase ) )
			{
				var cat = ModelCatalog.Resolve( entry.FileName );
				var mdlLoader = new Model3doLoader( entry )
				{
					Flags = cat.Flags
				};
				context.Add( ResourceType.Model, cat.VirtualPath, mdlLoader );
				_modelUrls[entry.InternalPath] = mdlLoader.Path;
			}
			else if ( ext.Equals( ".jkl", StringComparison.OrdinalIgnoreCase ) &&
				!entry.FileName.Equals( "static.jkl", StringComparison.OrdinalIgnoreCase ) )
			{
				context.Add( ResourceType.Scene, displayPath, new JklMapLoader( entry ) );
			}
			else if ( ext.Equals( ".wav", StringComparison.OrdinalIgnoreCase ) )
			{
				var sndLoader = new WavSoundLoader( entry );
				context.Add( ResourceType.Sound, displayPath, sndLoader );
				_soundUrls[entry.InternalPath] = sndLoader.Path;
			}
		}

		MountSprites( context );
		MountAmmo( context );
		MountLooseMusic( context );
		RegisterNpcPrefabs( context );
		RegisterItemPrefabs( context );
		RegisterWeaponPrefabs( context );
		RegisterCharacterPrefabs( context );

		IsMounted = true;
		return Task.CompletedTask;
	}

	private void MountSprites( MountContext context )
	{
		foreach ( var entry in Archives.Entries )
		{
			if ( !entry.InternalPath.EndsWith( ".spr", StringComparison.OrdinalIgnoreCase ) )
				continue;

			SprFile spr;
			try
			{
				spr = SprFile.Parse( entry.ReadBytes(), entry.InternalPath );
			}
			catch ( Exception e ) when ( e is InvalidDataException or IOException )
			{
				Log.Trace( $"{Title}: skipping sprite {entry.InternalPath}: {e.Message}" );
				continue;
			}

			if ( !TryResolveMaterialEntry( spr.MaterialName, out var matEntry ) )
				continue;

			var palette = ResolvePaletteForMaterial( matEntry );
			var mat = TryLoadMatFile( matEntry, palette );
			if ( mat is null || mat.CelCount <= 0 )
				continue;

			var stem = Path.GetFileNameWithoutExtension( entry.FileName ).ToLowerInvariant();
			var frameUrls = new string[mat.CelCount];
			for ( int c = 0; c < mat.CelCount; c++ )
			{
				var texLoader = new MatCelTextureLoader( matEntry, palette, c );
				context.Add( ResourceType.Texture, $"sprites/frames/{stem}_cel{c}", texLoader );
				frameUrls[c] = texLoader.Path;
			}

			var sprLoader = new SithSpriteLoader( frameUrls );
			context.Add( ResourceType.GameResource, $"sprites/{stem}.sprite", sprLoader );
			_sprFiles[entry.FileName] = spr;
			_spriteUrls[entry.FileName] = sprLoader.Path;
		}
	}

	private void MountAmmo( MountContext context )
	{
		context.Add( ResourceType.GameResource, "ammo/energy.ammo", new SithAmmoLoader( "Energy", 500 ) );
		context.Add( ResourceType.GameResource, "ammo/power.ammo", new SithAmmoLoader( "Power", 500 ) );
		context.Add( ResourceType.GameResource, "ammo/railcharges.ammo", new SithAmmoLoader( "Rail Charges", 30 ) );
		context.Add( ResourceType.GameResource, "ammo/thermaldetonators.ammo", new SithAmmoLoader( "Thermal Detonators", 30 ) );
		context.Add( ResourceType.GameResource, "ammo/sequencercharges.ammo", new SithAmmoLoader( "Sequencer Charges", 30 ) );
	}

	private void RegisterWeaponPrefabs( MountContext context )
	{
		foreach ( var weaponDef in DefaultWeapons )
		{
			if ( Archives.TryFindByName( weaponDef.PickupModel3do, out _, "3do" ) )
			{
				var loader = new SithWeaponPrefabLoader( weaponDef );
				loader.Tags.Add( "weapon" );
				context.Add( ResourceType.PrefabFile, $"entities/weapons/{weaponDef.Id}.prefab", loader );
			}
		}
	}

	private void RegisterItemPrefabs( MountContext context )
	{
		foreach ( var itemDef in SithItemPrefabLoader.DefaultCatalog )
		{
			if ( Archives.TryFindByName( itemDef.Model3do, out _, "3do" ) )
			{
				var loader = new SithItemPrefabLoader( itemDef );
				loader.Tags.Add( "item" );
				var folder = itemDef.Kind == SithItemKind.Powerup ? "entities/pickups" : "entities/items";
				context.Add( ResourceType.PrefabFile, $"{folder}/{itemDef.Id}.prefab", loader );
			}
		}
	}

	private void RegisterNpcPrefabs( MountContext context )
	{
		foreach ( var npcDef in SithNpcPrefabLoader.DefaultRoster )
		{
			if ( Archives.TryFindByName( npcDef.Model3do, out _, "3do" ) )
			{
				var loader = new SithNpcPrefabLoader( npcDef );
				loader.Tags.Add( "npc" );
				context.Add( ResourceType.PrefabFile, $"entities/npcs/{npcDef.Id}.prefab", loader );
			}
		}
	}

	private void RegisterCharacterPrefabs( MountContext context )
	{
		foreach ( var charDef in SithCharacterPrefabLoader.BuildCatalog( this ) )
		{
			if ( Archives.TryFindByName( charDef.Model3do, out _, "3do" ) )
			{
				var loader = new SithCharacterPrefabLoader( charDef );
				loader.Tags.Add( "item" );
				context.Add( ResourceType.PrefabFile, $"entities/characters/{charDef.Id}.prefab", loader );
			}
		}
	}

	private void MountLooseMusic( MountContext context )
	{
		_musicTrackUrls.Clear();
		if ( FileSystem?.DirectoryExists( "MUSIC" ) != true )
			return;

		foreach ( var relative in FileSystem.FindFile( "MUSIC", "*.ogg", true ) )
		{
			var normRelative = GobFile.NormalizePath( relative );
			var filePath = $"MUSIC/{relative.Replace( '\\', '/' )}";
			var displayPath = Path.ChangeExtension( $"music/{normRelative}", null );
			var loader = new OggMusicLoader( filePath );
			context.Add( ResourceType.Sound, displayPath, loader );

			var stem = Path.GetFileNameWithoutExtension( normRelative );
			if ( stem.StartsWith( "track", StringComparison.OrdinalIgnoreCase ) &&
				int.TryParse( stem[5..], out int trackNum ) )
			{
				_musicTrackUrls[trackNum] = loader.Path;
			}
		}
	}

	private void LoadPalettes()
	{
		_levelPalettes.Clear();
		DefaultPalette = null;

		if ( Archives.TryFindByName( DefaultColormapName, out var defaultEntry, "misc/cmp", "cmp" ) )
			DefaultPalette = CmpPalette.Parse( defaultEntry.ReadBytes(), defaultEntry.InternalPath );
		else if ( Archives.TryFindByName( "dflt.cmp", out var dfltEntry, "misc/cmp", "cmp" ) )
			DefaultPalette = CmpPalette.Parse( dfltEntry.ReadBytes(), dfltEntry.InternalPath );

		var preferred = new Dictionary<string, (string Name, CmpPalette Palette)>( StringComparer.OrdinalIgnoreCase );
		foreach ( var entry in Archives.Entries )
		{
			if ( !entry.InternalPath.EndsWith( ".cmp", StringComparison.OrdinalIgnoreCase ) )
				continue;

			var palette = CmpPalette.Parse( entry.ReadBytes(), entry.InternalPath );
			DefaultPalette ??= palette;

			var baseName = Path.GetFileNameWithoutExtension( entry.FileName );
			if ( baseName.Length < 2 ||
				baseName.Equals( "dflt", StringComparison.OrdinalIgnoreCase ) ||
				baseName.Equals( "uicolormap", StringComparison.OrdinalIgnoreCase ) )
			{
				continue;
			}

			var prefix = baseName[..2];
			if ( !preferred.TryGetValue( prefix, out var existing ) ||
				(IsVariantColormap( existing.Name ) && !IsVariantColormap( baseName )) )
			{
				preferred[prefix] = (baseName, palette);
			}
		}

		foreach ( var (prefix, info) in preferred )
			_levelPalettes[prefix] = info.Palette;

		if ( DefaultPalette is null )
			throw new InvalidDataException( $"{Title}: no .CMP colormap found in mounted archives." );
	}

	private static bool IsVariantColormap( string name )
	{
		return name.Contains( "red", StringComparison.OrdinalIgnoreCase )
			|| name.Contains( "yellow", StringComparison.OrdinalIgnoreCase );
	}

	private CmpPalette ResolvePaletteForMaterial( GobEntry entry )
	{
		var baseName = Path.GetFileNameWithoutExtension( entry.FileName );
		if ( baseName.Length >= 2 && _levelPalettes.TryGetValue( baseName[..2], out var levelPalette ) )
			return levelPalette;

		return DefaultPalette;
	}

	protected override void Shutdown() => ReleaseArchives();

	private void BuildModelPuppetIndex()
	{
		_modelPuppets.Clear();
		Templates = new ActorTemplateCatalog();
		if ( Archives is null )
			return;

		var spJkls = new List<GobEntry>();
		var otherJkls = new List<GobEntry>();
		GobEntry staticEntry = null;
		foreach ( var entry in Archives.Entries )
		{
			if ( !entry.InternalPath.EndsWith( ".jkl", StringComparison.OrdinalIgnoreCase ) )
				continue;

			if ( entry.FileName.Equals( "static.jkl", StringComparison.OrdinalIgnoreCase ) )
				staticEntry = entry;
			else if ( !entry.FileName.StartsWith( "m", StringComparison.OrdinalIgnoreCase ) &&
				!entry.FileName.StartsWith( "c", StringComparison.OrdinalIgnoreCase ) )
				spJkls.Add( entry );
			else
				otherJkls.Add( entry );
		}

		spJkls.Sort( ( a, b ) => StringComparer.OrdinalIgnoreCase.Compare( a.FileName, b.FileName ) );
		otherJkls.Sort( ( a, b ) => StringComparer.OrdinalIgnoreCase.Compare( a.FileName, b.FileName ) );

		var staticTemplates = new Dictionary<string, (string Model, string Puppet)>( StringComparer.OrdinalIgnoreCase );
		if ( staticEntry is not null )
		{
			var bytes = staticEntry.ReadBytes();
			Templates.ParseJklTemplates( bytes );
			ScanJklTemplates( bytes, staticTemplates );
		}

		foreach ( var jkl in spJkls )
		{
			var bytes = jkl.ReadBytes();
			Templates.ParseJklTemplates( bytes );
			var localTemplates = new Dictionary<string, (string Model, string Puppet)>( staticTemplates, StringComparer.OrdinalIgnoreCase );
			ScanJklTemplates( bytes, localTemplates );
		}

		foreach ( var jkl in otherJkls )
		{
			var bytes = jkl.ReadBytes();
			Templates.ParseJklTemplates( bytes );
			var localTemplates = new Dictionary<string, (string Model, string Puppet)>( staticTemplates, StringComparer.OrdinalIgnoreCase );
			ScanJklTemplates( bytes, localTemplates );
		}

		Templates.BuildIndex();
	}

	private void ScanJklTemplates( byte[] jklBytes, Dictionary<string, (string Model, string Puppet)> templates )
	{
		using var reader = new StreamReader( new MemoryStream( jklBytes, writable: false ), Encoding.ASCII );
		bool inTemplates = false;

		while ( reader.ReadLine() is { } raw )
		{
			int commentIdx = raw.IndexOf( '#' );
			var line = (commentIdx >= 0 ? raw[..commentIdx] : raw).Trim();
			if ( line.Length == 0 )
				continue;

			if ( !inTemplates )
			{
				if ( line.StartsWith( "World templates", StringComparison.OrdinalIgnoreCase ) )
					inTemplates = true;
				continue;
			}

			if ( line.Equals( "end", StringComparison.OrdinalIgnoreCase ) ||
				line.StartsWith( "SECTION:", StringComparison.OrdinalIgnoreCase ) )
			{
				break;
			}

			var tokens = line.Split( (char[])null, StringSplitOptions.RemoveEmptyEntries );
			if ( tokens.Length < 2 )
				continue;

			string name = tokens[0];
			string basedOn = tokens[1];
			templates.TryGetValue( basedOn, out var inherited );
			string model3d = inherited.Model;
			string puppet = inherited.Puppet;

			for ( int i = 2; i < tokens.Length; i++ )
			{
				int eq = tokens[i].IndexOf( '=' );
				if ( eq <= 0 )
					continue;

				var key = tokens[i][..eq];
				var val = tokens[i][(eq + 1)..];
				if ( key.Equals( "model3d", StringComparison.OrdinalIgnoreCase ) )
					model3d = val;
				else if ( key.Equals( "puppet", StringComparison.OrdinalIgnoreCase ) )
					puppet = val;
			}

			templates[name] = (model3d, puppet);

			if ( !string.IsNullOrWhiteSpace( model3d ) &&
				!string.IsNullOrWhiteSpace( puppet ) &&
				!model3d.Equals( "none", StringComparison.OrdinalIgnoreCase ) &&
				!puppet.Equals( "none", StringComparison.OrdinalIgnoreCase ) )
			{
				var modelKey = Path.GetFileName( model3d );
				var pupVal = Path.GetFileName( puppet );
				if ( !_modelPuppets.TryGetValue( modelKey, out var list ) )
					_modelPuppets[modelKey] = list = [];

				if ( !list.Contains( pupVal, StringComparer.OrdinalIgnoreCase ) )
					list.Add( pupVal );
			}
		}
	}

	private void LoadMapTitles()
	{
		var titles = new UniStrings();
		foreach ( var uniEntry in Archives.FindAll( "misc/cogstrings.uni" ) )
			titles.ParseAndMerge( uniEntry.ReadBytes() );

		_mapTitles = titles;
	}

	private void LoadUiStrings()
	{
		var strings = new UniStrings();
		foreach ( var uniEntry in Archives.FindAll( "ui/jkstrings.uni" ) )
			strings.ParseAndMerge( uniEntry.ReadBytes() );

		_jkStrings = strings;
	}

	private void ReleaseArchives()
	{
		Archives?.Dispose();
		Archives = null;
		DefaultPalette = null;
		_materialUrls.Clear();
		_modelUrls.Clear();
		_soundUrls.Clear();
		_soundDurations.Clear();
		_loopingSounds.Clear();
		_musicTrackUrls.Clear();
		_soundClasses.Clear();
		_aiFiles.Clear();
		_model3doCache.Clear();
		_rhandPivotOffsets.Clear();
		_matDimensions.Clear();
		_matFileCache.Clear();
		_sprFiles.Clear();
		_spriteUrls.Clear();
		_levelPalettes.Clear();
		_modelPuppets.Clear();
		_pupCache.Clear();
		_keyCache.Clear();
		_mapTitles = null;
		_jkStrings = null;
		Templates = null;
	}
}

public sealed class JediKnightMount : SithMount
{
	public override string Ident => "jkdf2";
	public override string Title => "STAR WARS Jedi Knight: Dark Forces II";
	public override long AppId => 32380;

	protected override string RequiredFile => "Resource/Res2.gob";

	protected override IReadOnlyList<string> ArchivePaths =>
	[
		"Resource/Res1hi.gob",
		"Resource/Res2.gob",
		"Episode/JK1.GOB",
		"Episode/JK1MP.GOB",
		"Episode/JK1CTF.GOB",
	];
}
