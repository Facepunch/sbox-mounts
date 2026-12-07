using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.Linq;
using UnrealEngine2.Formats;
using UnrealEngine2.KillingFloor.Effects;

namespace UnrealEngine2.KillingFloor;

/// <summary>
/// Killing Floor's own particle effects as s&amp;box particle prefabs: <c>effects/&lt;Package&gt;/&lt;Class&gt;.prefab</c>,
/// built by the shared <see cref="Base.ParticleEmitterPrefab"/> from the emitters <see cref="KfEmitters"/> reads out
/// of the install's script packages. Each sprite texture gets a sheet texture and a <c>.sprite</c> for its
/// sub-images, as Postal 2's effects do. Only effects something uses are registered.
/// </summary>
public sealed partial class GameMount
{
	KfEmitters emitters;
	readonly Dictionary<string, string> effects = new( StringComparer.OrdinalIgnoreCase );
	readonly HashSet<string> sheets = new( StringComparer.OrdinalIgnoreCase );
	readonly List<(ResourceType Type, string Path, ResourceLoader Loader)> pendingEffects = new();

	/// <summary>
	/// Queues the prefab for a KF effect class (<c>KFMod.KFMonsterFlame</c>, or unqualified) and returns its relative
	/// path, or null when the class can't be read. <paramref name="loop"/> keeps it emitting until it is destroyed.
	/// Call <see cref="AddEffects"/> to add the queued resources.
	/// </summary>
	internal string RegisterEffect( string effectClass, bool loop )
	{
		if ( string.IsNullOrEmpty( effectClass ) || GameFiles is null ) return null;
		// Unqualified class references (class'KFMonsterFlame') are in the referencing script's package.
		if ( !effectClass.Contains( '.' ) ) effectClass = $"{Scripts?.Get( effectClass )?.Package ?? "KFMod"}.{effectClass}";
		if ( effects.TryGetValue( effectClass, out var known ) ) return known;

		// Killing Floor reuses Red Orchestra's effects for some weapons (the LAW and M79's PanzerfaustTrail, muzzle flashes).
		emitters ??= new KfEmitters( GameFiles, "Engine", "ROEffects", "KFMod" );
		var layers = emitters.Read( effectClass );
		if ( layers is not { Length: > 0 } ) return effects[effectClass] = null;
		var path = $"effects/{effectClass.Replace( '.', '/' )}.prefab";
		var parts = layers.Select( SpriteLayer ).ToArray();
		pendingEffects.Add( (ResourceType.PrefabFile, path, new KfEffectPrefab( parts, loop, emitters.ReadLight( effectClass ) )) );
		return effects[effectClass] = path;
	}

	void AddEffects( MountContext context )
	{
		foreach ( var (type, path, loader) in pendingEffects ) context.Add( type, path, loader );
		pendingEffects.Clear();
	}

	Base.ParticleEmitterPrefab.Layer SpriteLayer( UnrealParticleEmitter layer )
	{
		// Same sheet layout as Postal 2 (WeaponCatalog.Assets.RegisterSheet): one sheet per texture and subdivision.
		// PTDS_Modulated (2) sprites, KF's blood sprays, multiply the scene: their sheet is converted for alpha blending.
		bool modulated = layer.DrawStyle == 2;
		var bitmap = $"textures/{layer.Texture}.vtex";
		var sheet = $"textures/particles/{layer.Texture}_{layer.Columns}x{layer.Rows}{(modulated ? "_modulated" : "")}.vtex";
		if ( sheets.Add( sheet ) )
		{
			pendingEffects.Add( (ResourceType.Texture, sheet, new Base.GameMount.SheetTexture( bitmap, layer.Columns, layer.Rows, modulated )) );
			pendingEffects.Add( (ResourceType.GameResource, System.IO.Path.ChangeExtension( sheet, "sprite" ), new Base.TextureSprite( sheet )) );
		}
		return new( layer, System.IO.Path.ChangeExtension( sheet, "sprite" ), Modulated: modulated );
	}
}
