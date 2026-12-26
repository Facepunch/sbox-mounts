using System;
using EvolutionEngine.Formats;

namespace EvolutionEngine;

/// <summary>What comes out of an enemy where it is hit.</summary>
/// <param name="Effect">Points away from the wound. Can be null.</param>
/// <param name="Mark">The effect that leaves blood on what is near, or null.</param>
/// <param name="MarkReach">How far away that can be, in inches.</param>
internal sealed record NpcWound( string Effect, WarframeSound[] Sounds, string Mark, float MarkReach );

/// <summary>What the packages say about the body of an enemy. Each avatar is read once.</summary>
internal sealed class NpcBodyData
{
	/// <summary>In the game the weapon decides what a hit looks like on each material. This is the one that most ordinary guns share.</summary>
	const string HitEffect = "/Lotus/Fx/Weapons/Basic/Ballistic/Impacts/BallisticHitEffectMedium";
	const string InfestedFlesh = "TECHNOCITE_FLESH", Robot = "ROBOTIC_FLESH";
	/// <summary>Attachments can have attachments.</summary>
	const int DeepestAttachment = 4;
	/// <summary>In seconds. A body that the game removes sooner than this bursts instead of falling.</summary>
	const float ShortestCorpse = 1;

	static readonly Dictionary<string, NpcBodyData> Cache = [];
	static WarframeMount _mount;

	readonly FxLibrary _library;
	readonly SoundLibrary _sounds;

	/// <summary>The game's name for what it is made of.</summary>
	public string Material { get; }
	/// <summary>What is on it for as long as it lives, with how many of these enemies have it, from 0 to 1.</summary>
	public IReadOnlyList<(PlacedEffect Effect, float Chance)> Always { get; }
	public NpcWound Body { get; }
	public NpcWound Head { get; }
	/// <summary>Comes on top of the wound when the head is hit. Can be null.</summary>
	public string HeadEffect { get; }
	public WarframeSound HeadSound { get; }
	public WarframeSound DeathSound { get; }
	public PlacedEffect[] Death { get; }
	/// <summary>When the body disappears. Often empty.</summary>
	public PlacedEffect[] End { get; }
	/// <summary>Whether it also shows <see cref="End"/> as it dies.</summary>
	public bool Bursts { get; }
	/// <summary>The bone in the middle of the body, or null.</summary>
	public string Middle { get; }

	NpcBodyData( WarframeMount mount, FxData avatar )
	{
		(_library, _sounds) = (mount.Effects, mount.Sounds);
		var always = new List<(PlacedEffect, float)>();
		AddAttached( always, avatar, null, global::Transform.Zero, 1, 0 );
		Always = always;

		var damage = _library.Find( avatar.Link( "DamageControllerType" ) );
		// The packages name infested flesh for only some of the infested. The others have the flesh of the soldiers they are made from.
		bool isInfested = avatar.Text( "Faction" ) == "Infestation";
		Material = isInfested ? InfestedFlesh : MaterialOf( TypeIn( avatar, "RaycastProxy" ) ) ?? "FLESH";
		Body = Wound( Material );
		Head = Body;
		if ( damage is null ) return;

		var (folder, proxies) = damage.List( "HitProxies" );
		var head = proxies.FirstOrDefault( x => PropertyNode.IsSet( x["Type"]?.Value ) && x["BoneName"]?.Value == avatar.Text( "HeadBone" ) );
		if ( !isInfested && head is not null && MaterialOf( PackagesBin.ResolvePath( folder, head["Type"].Value ) ) is { } headMaterial && headMaterial != Material ) Head = Wound( headMaterial );
		// Robots inherit the blood of the soldiers, and so do some of the infested, which have a version of their own.
		if ( Material != Robot && TypeIn( damage, "HeadShotEffect" ) is { } spray ) HeadEffect = isInfested && _library.Find( spray + "Infested" ) is { } own ? own.Path : spray;
		HeadSound = SoundIn( damage, "HeadShotSounds" );
		DeathSound = SoundIn( damage, "DeathSounds" );

		Death = PlacedEffect.List( _library, damage, "CreatedOnDeath" );
		var ash = _library.Find( damage.Link( "DeathEffectType" ) );
		End = new[] { Placed( damage, "CreateOnDestroy" ), ash is null ? null : Placed( ash, "DeathEffectChild" ) }.Where( x => x is not null ).ToArray();
		Bursts = damage.Number( "DestroyCorpseTime", float.PositiveInfinity ) < ShortestCorpse;
		Middle = damage.Text( "BonePelvis" );
	}

	/// <summary>Returns null when the game has no such avatar.</summary>
	public static NpcBodyData Find( WarframeMount mount, string avatar )
	{
		if ( string.IsNullOrEmpty( avatar ) || mount is not { Effects: { } library, Sounds: not null } ) return null;
		if ( _mount != mount )
		{
			_mount = mount;
			Cache.Clear();
		}
		if ( Cache.TryGetValue( avatar, out var data ) ) return data;
		return Cache[avatar] = library.Find( avatar ) is { } entry ? new( mount, entry ) : null;
	}

	/// <summary>The game's material of an enemy, or null for everything else.</summary>
	public static string MaterialOf( GameObject target )
	{
		if ( !target.IsValid() || target.GetComponentInParent<WarframeNpc>() is not { } npc ) return null;
		return Find( Sandbox.Mounting.Directory.Get( "warframe" ) as WarframeMount, npc.AvatarPath )?.Material;
	}

	/// <summary>The effects among what is attached to something, and to that in turn.</summary>
	/// <param name="bone">Of the body, that <paramref name="holder"/> is on.</param>
	void AddAttached( List<(PlacedEffect, float)> found, FxData holder, string bone, Transform place, float chance, int depth )
	{
		var (folder, items) = holder.List( "AutoSimChildren" );
		foreach ( var item in items )
		{
			if ( PlacedEffect.Read( folder, item ) is not { } child || _library.Find( child.Path ) is not { } data ) continue;
			float share = chance * (item["Chance"]?.Number ?? 255) / 255;
			var at = child.Bone is null ? place.ToWorld( child.Offset ?? global::Transform.Zero ) : child.Offset ?? global::Transform.Zero;
			if ( data.Kind is not (FxKind.Unknown or FxKind.Decoration) ) found.Add( (new( child.Path, child.Bone ?? bone, at ), share) );
			// The model leaves out the pieces that only some of them have, so nothing can be on those.
			else if ( share >= 1 && depth < DeepestAttachment ) AddAttached( found, data, child.Bone ?? bone, at, share, depth + 1 );
		}
	}

	NpcWound Wound( string material )
	{
		if ( _library.Find( HitEffect ) is not { } hit ) return new( null, [], null, 0 );
		if ( hit[$"Create:{material}"] is null ) material = material == Robot ? "METAL" : "DEFAULT";
		var effect = _library.Find( hit.Link( $"Create:{material}" ) );
		var (folder, sounds) = hit.List( $"Sound:{material}" );
		return new( effect?.Path, sounds.Where( x => PropertyNode.IsSet( x.Value ) ).Select( x => _sounds.Find( PackagesBin.ResolvePath( folder, x.Value ) ) ).Where( x => x is not null ).ToArray(),
			effect?.Link( "SurfaceSpawnChild" ), (effect?.Number( "SurfaceHitRaycastLength" ) ?? 0) * ModelLoader.InchesPerMeter );
	}

	/// <param name="proxy">The entry of a shape that can be hit.</param>
	string MaterialOf( string proxy )
	{
		const string prefix = "ST_";
		var surface = _library.Find( _library.Find( proxy )?.Link( "PhysicsMaterial" ) )?.Text( "SurfaceType" );
		return surface?.StartsWith( prefix, StringComparison.Ordinal ) == true ? surface[prefix.Length..] : null;
	}

	/// <summary>The type in a block, as an absolute path. Null when there is none.</summary>
	static string TypeIn( FxData data, string key )
	{
		var (folder, items) = data.List( key );
		return items.FirstOrDefault( x => x.Name == "Type" )?.Value is { } type && PropertyNode.IsSet( type ) ? PackagesBin.ResolvePath( folder, type ) : null;
	}

	static PlacedEffect Placed( FxData data, string key ) => PlacedEffect.Read( data.List( key ).Folder, data[key] );

	/// <summary>The sound for shots. Nothing tells what an enemy was hit with, and the game has the same sound for most.</summary>
	WarframeSound SoundIn( FxData damage, string key )
	{
		var (folder, items) = damage.List( key );
		return items.FirstOrDefault( x => x["HitType"]?.Value == "DHT_TRACE" )?["Sound"]?.Value is { } sound && PropertyNode.IsSet( sound ) ? _sounds.Find( PackagesBin.ResolvePath( folder, sound ) ) : null;
	}
}
