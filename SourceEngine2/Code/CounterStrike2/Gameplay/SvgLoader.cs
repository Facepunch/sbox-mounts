using System.Collections.Generic;
using System.Linq;
using Sandbox;
using Sandbox.Mounting;
using SourceEngine2.Base;
using SourceEngine2.Formats;
using System;
using System.Text;

namespace SourceEngine2.CounterStrike2;

sealed class SvgLoader( Content content, string file ) : ResourceLoader
{
	protected override object Load()
	{
		if ( content.Read( file ) is not { } bytes )
			return null;

		var svg = Encoding.UTF8.GetString( CompiledResource.Read( bytes ).GetBlock( "DATA" ) );
		return Texture.CreateFromSvgSource( svg[Math.Max( 0, svg.IndexOf( '<' ) )..], null, null, null );
	}
}
