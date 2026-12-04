float3 SourceNormalize( float3 normal )
{
	float lengthSquared = dot( normal, normal );
	return lengthSquared > 1e-8 ? normal * rsqrt( max( lengthSquared, 1e-8 ) ) : float3( 0, 0, 1 );
}

float3 SourceSsBumpNormal( float3 weights )
{
	return SourceNormalize( float3( 0.81649658 * weights.r - 0.40824829 * ( weights.g + weights.b ),
		0.70710678 * ( weights.g - weights.b ), 0.57735027 * dot( weights, float3( 1, 1, 1 ) ) ) );
}

void SourceDetail( inout float4 color, float4 detail, inout float3 normal, out float3 emission, float amount, int mode, bool lightmapped )
{
	emission = 0;
	switch ( mode )
	{
		case 0: color.rgb *= lerp( float3( 1, 1, 1 ), detail.rgb * 2, amount ); break;
		case 1: color.rgb += detail.rgb * amount; break;
		case 2: color.rgb = lerp( color.rgb, detail.rgb, detail.a * amount ); break;
		case 3: color = lerp( color, detail, amount ); break;
		case 4:
			color.rgb = lerp( color.rgb, detail.rgb, ( 1 - color.a ) * amount );
			color.a = detail.a;
			break;
		case 5: emission = detail.rgb * amount; break;
		case 6:
		{
			float multiplier = amount >= 0.5 ? rcp( max( amount, 0.001 ) ) : 4 * amount;
			float offset = amount >= 0.5 ? 1 - multiplier : -0.5 * multiplier;
			emission = saturate( detail.rgb * multiplier + offset );
			break;
		}
		case 7: color.rgb *= lerp( 1, 2 * lerp( detail.r, detail.a, color.a ), amount ); break;
		case 8: color *= lerp( float4( 1, 1, 1, 1 ), detail, amount ); break;
		case 9: color.a *= lerp( 1, detail.a, amount ); break;
		case 10:
		{
			if ( lightmapped ) break;
			float3 detailNormal = SourceSsBumpNormal( detail.rgb );
			normal = SourceNormalize( lerp( normal, float3( normal.xy + detailNormal.xy, normal.z * detailNormal.z ), amount ) );
			color.rgb *= lerp( 1, dot( detail.rgb, float3( 0.66666667, 0.66666667, 0.66666667 ) ), amount );
			break;
		}
		case 11: color.rgb *= dot( detail.rgb, float3( 0.66666667, 0.66666667, 0.66666667 ) ); break;
		case 12: color.rgb = saturate( saturate( color.rgb * 2 ) * detail.a + 1 - detail.a ) * detail.rgb; break;
		case 13: color.rgb = lerp( color.rgb, detail.rgb, detail.a ); break;
	}
}
