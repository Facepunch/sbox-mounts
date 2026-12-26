using System;
using System.Collections.Generic;
using System.Linq;

namespace DXDecompiler.Chunks
{
	public static class EnumExtensions
	{
		public static string GetDescription(this Enum value, ChunkType chunkType = ChunkType.Unknown)
		{
			return value.GetAttributeValue<DxbcDescriptionAttribute, string>((a, v) =>
			{
				var attribute = a.FirstOrDefault(x => x.ChunkType == chunkType);
				if(attribute == null)
					return v.ToString();
				return attribute.Description;
			});
		}

		public static TValue GetAttributeValue<TAttribute, TValue>(this Enum value,
			Func<TAttribute[], Enum, TValue> getValueCallback)
			where TAttribute : Attribute
		{
			return getValueCallback( GetAttribute<TAttribute>( value ), value );
		}

		private static TAttribute[] GetAttribute<TAttribute>(Enum value)
			where TAttribute : Attribute
		{
			return Array.Empty<TAttribute>();
		}
	}
}
