using System;

namespace Source1;

partial class MapLoader
{
	Material LoadWorldMaterial( BspFile bsp, int texDataIdx, int page, Material defaultMaterial, bool noDecals = false )
	{
		Material material = null;
		var matName = bsp.GetTexDataString( texDataIdx );
		if ( !string.IsNullOrEmpty( matName ) )
		{
			var path = VmtFile.NormalizePath( matName, ".vmt" );
			if ( Host.GetContentPath( path, ContentRoot ) is null )
				path = $"{GetBaseMaterialPath( path[..^4] )}.vmt";
			if ( Host.GetContentPath( path, ContentRoot ) is not null )
				material = Host.LoadContentMaterial( path, ContentRoot );
			else
				Log.Trace( $"{FullPath}: world material '{matName}' is missing; using the engine default material." );
		}

		material ??= defaultMaterial;
		var sourceSurface = SourceMaterialBuilder.IsSurfaceShader( material );
		var lightmapped = page >= 0 && SourceMaterialBuilder.IsLitSurfaceShader( material );
		if ( sourceSurface )
		{
			page = lightmapped ? page : -1;
			var key = (material, page, noDecals);
			if ( _worldMaterials.TryGetValue( key, out var cached ) )
				return cached;

			var variantName = $"{ResourcePrefix}_lightmap_{texDataIdx}_{page}{(noDecals ? "_nodecal" : "")}.vmat";
			var bindings = lightmapped ? _bakedShadowBindings.Snapshot() : new SourceMaterialOverrides { MapSurface = true };
			if ( noDecals )
				bindings.Flags["g_flSourceReceiveDecals"] = false;
			if ( lightmapped )
			{
				var fourWay = material.ShaderName == "shaders/source1/lightmapped_4wayblend.shader";
				if ( fourWay )
				{
					bindings.Features["F_SOURCE_LIGHTMAP"] = 1;
					bindings.Features["F_SOURCE_LIGHTMAP_HDR"] = bsp.Hdr ? 1 : 0;
				}
				else
					bindings.Integers["g_nSourceLightmap"] = bsp.Hdr ? 2 : 1;
				BindLightmap( bindings, page, bsp.Hdr && !fourWay );
			}

			material = Host.CreateMaterialVariant( material, variantName, bindings );
			_worldMaterials.Add( key, material );
		}

		return material;
	}

	// Most geometry can stay in the static batches, including named overlays
	// that no entity can switch.
	void CollectTextureTargets( BspFile bsp )
	{
		foreach ( var toggle in bsp.Entities )
		{
			if ( toggle.Get( "classname" ) != "env_texturetoggle" || toggle.Get( "target" ) is not { Length: > 0 } target ) continue;
			foreach ( var entity in BspEntityConnection.ResolveTargets( toggle, target, bsp.Entities ) )
			{
				if ( entity.Get( "classname" ) == "info_overlay_accessor" )
					_overlayTargets[entity.Integer( "OverlayID", -1 )] = entity.Get( "targetname" );
				else if ( entity.Get( "model" ) is { Length: > 1 } model && model[0] == '*' && int.TryParse( model.AsSpan( 1 ), out int index ) && index > 0 )
					_textureToggleBrushes.Add( index );
			}
		}
	}

	readonly record struct TextureSlot( Material Material, Material Source = null );

	// Use material groups for ToggleTexture. Only the VTF frame changes, so the
	// authored lightmap, overlay pass and other materials on the brush are preserved.
	void AddTextureFrames( ModelBuilder builder, List<TextureSlot> slots )
	{
		if ( slots is not { Count: > 0 } ) return;
		var textures = slots.Select( s => Host.GetMaterialSource( s.Source ?? s.Material )?.ToggleTexture() ).ToArray();
		var count = textures.Max( t => t?.FrameCount ?? 0 );
		if ( count < 2 ) return;
		for ( int frame = 0; frame < count; frame++ )
		{
			var group = builder.AddMaterialGroup( $"Frame {frame}" );
			for ( int i = 0; i < slots.Count; i++ )
			{
				var material = slots[i].Material;
				if ( textures[i] is { FrameCount: > 1 } texture && frame % texture.FrameCount != 0 )
				{
					material = material.CreateCopy();
					material.Set( "g_tColor", texture.GetFrame( frame % texture.FrameCount ) );
				}
				group.AddMaterial( material );
			}
		}
	}

	static string GetBaseMaterialPath( string path )
	{
		const string mapsPrefix = "materials/maps/";
		if ( !path.StartsWith( mapsPrefix, StringComparison.Ordinal ) )
			return path;
		var slash = path.IndexOf( '/', mapsPrefix.Length );
		if ( slash < 0 )
			return path;
		var realPath = path[(slash + 1)..];
		var last = realPath.LastIndexOf( '_' );
		var second = last > 0 ? realPath.LastIndexOf( '_', last - 1 ) : -1;
		var first = second > 0 ? realPath.LastIndexOf( '_', second - 1 ) : -1;
		if ( first > 0 && int.TryParse( realPath.AsSpan( first + 1, second - first - 1 ), out _ ) && int.TryParse( realPath.AsSpan( second + 1, last - second - 1 ), out _ ) && int.TryParse( realPath.AsSpan( last + 1 ), out _ ) )
			realPath = realPath[..first];
		return $"materials/{realPath}";
	}
}
