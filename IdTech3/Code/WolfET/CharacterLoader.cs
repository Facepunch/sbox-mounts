using IdTech3.Formats;

namespace IdTech3;

/// <summary>A playable ET class combines its dressed body, head and class equipment.</summary>
sealed class CharacterLoader( GameData game, string path, MdxBank bodyRig ) : ResourceLoader<IdTech3Mount>
{
	protected override object Load()
	{
		var fields = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		var tokens = new Tokenizer( game.Fs.ReadText( path ) );
		if ( !tokens.Next().Equals( "characterDef", StringComparison.OrdinalIgnoreCase ) || tokens.Next() != "{" ) return null;
		while ( !tokens.AtEnd )
		{
			var key = tokens.Next();
			if ( key == "}" ) break;
			fields[key] = tokens.Next();
		}

		if ( !fields.TryGetValue( "mesh", out var mesh ) || !fields.TryGetValue( "skin", out var skin ) ) return null;
		var body = Mdm.Load( game.Read( mesh ), bodyRig.BindPose, path );
		if ( body is null ) return null;
		var bodySkin = SkinFile.Parse( game.Fs.ReadText( $"{PathUtil.StripExtension( mesh )}_{skin}.skin" ) );
		foreach ( var surface in body.Surfaces )
			if ( bodySkin.TryGetValue( surface.Name, out var shader ) ) surface.Shader = shader;

		ModelData Attach( string model, ModelTag? mount, Dictionary<string, string> materials = null )
		{
			if ( mount is not { ParentBone: int bone } tag || model is null ) return null;
			materials ??= SkinFile.Parse( game.Fs.ReadText( $"{PathUtil.StripExtension( model )}_{skin}.skin" ) );
			var part = ModelReader.Load( game.Read( model ), model );
			if ( part is null ) return null;
			part.Transform( tag.Origin, tag.Axis );
			foreach ( var surface in part.Surfaces )
			{
				if ( materials.TryGetValue( surface.Name, out var shader ) ) surface.Shader = shader;
				for ( int i = 0; i < surface.Vertices.Count; i++ )
				{
					var vertex = surface.Vertices[i];
					vertex.B0 = bone;
					vertex.W0 = 1;
					surface.Vertices[i] = vertex;
				}
				body.Surfaces.Add( surface );
			}
			return part;
		}

		var headTag = body.FindTag( "tag_head" );
		var head = Attach( fields.GetValueOrDefault( "hudhead" ), headTag, SkinFile.Parse( game.Fs.ReadText( fields.GetValueOrDefault( "hudheadskin" ) ) ) );
		if ( head?.FindTag( "tag_mouth" ) is { } mouth )
		{
			mouth.ParentBone = headTag?.ParentBone;
			Attach( bodySkin.GetValueOrDefault( "md3_hat" ), mouth );
		}
		Attach( bodySkin.GetValueOrDefault( "md3_back" ), body.FindTag( "tag_back" ) );
		return ModelBuild.Build( Path, body, s => ModelSkins.Material( game, s, null ), bones: bodyRig.BindBones );
	}
}
