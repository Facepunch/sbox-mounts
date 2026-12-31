using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
    internal bool FogEligible( int index )
    {
        int field = Record( index ) + 36;
        return Word( field ) != 0 && (Word( Pointer( field ) ) & 4) != 0;
    }

    internal readonly record struct FogCommand( int R, int G, int B, float Start, float End, float Far )
    {
        internal bool Enabled => End > 0;

        internal static FogCommand Convert( int data, int r, int g, int b, int start, int end, float far )
        {
            float scale = data switch
            {
                4 or 5 => 82.5f, 14 => 145, 15 => 180, 17 => 95, 25 => 50, _ => 60
            };
            return new( r, g, b, (start - 980) * (data is 14 or 15 ? 5 : 1), (end - 998) * scale, far );
        }

        internal static FogCommand Train( int state ) =>
            Convert( 8, 168, 127, 90, 996, 1000, state == 5 ? 110 : 200 );

        internal static FogCommand Bike( bool jedi ) => jedi
            ? Convert( 17, 18, 9, 37, 950, 999, 500 )
            : Convert( 17, 220, 220, 230, 995, 999, 500 );
    }

    internal readonly record struct FogValues( float R, float G, float B, float Far, float Thickness )
    {
        internal static FogValues Mix( FogValues a, FogValues b, float t )
        {
            float MixComponent( float x, float y ) => (float)(x * (1.0 - t) + (double)y * t);
            return new( MixComponent( a.R, b.R ), MixComponent( a.G, b.G ), MixComponent( a.B, b.B ),
                MixComponent( a.Far, b.Far ), MixComponent( a.Thickness, b.Thickness ) );
        }
    }

    // Keep identity by pointer, even for byte-identical profile payloads.
    internal sealed class FogProfile( FogValues high, FogValues low, int lower, int upper, float duration )
    {
        internal float Duration => duration;
        // Humn 446430–4465A3 tests the current profile before the visual blend.
        internal bool SuppressesFire( float eyeZ ) => upper - lower < 6 && eyeZ <= upper &&
            (eyeZ < lower || eyeZ - lower < (upper - lower) * 0.5f);
        internal FogValues At( float z ) => z > upper ? high : z <= lower ? low :
            FogValues.Mix( low, high, (z - lower) / (upper - lower) );
    }

    internal sealed class FogMap( int data, FogProfile initial, FogProfile[] regions )
    {
        internal FogView NewView() => new( data, initial, regions );

        // Approved Gall camera change. Keep authored fog and gameplay ranges intact.
        internal float CameraFar( float far ) => data is 14 or 15 ? Math.Max( 440f, far ) : far;
    }

    internal (int Region, float EyeZ) FogSpawn( Region[] regions )
    {
        var group = ReadGroups().Find( g => g.Type == 0x48756d6e );
        Require( group.Count == 1 && group.Stride >= 432 );
        int p = Payload( group.Offset, 428 );
        int region = Big( Payload( Big( p + 108 ), 52 ) - 4 );
        Require( region >= 0 && region < regions.Length && regions[region].Value( 11 ) == Big( p + 420 ) );
        float eyeZ = BitConverter.Int32BitsToSingle( Big( p + 316 ) );
        Require( float.IsFinite( eyeZ ) );
        return (region, eyeZ);
    }

    internal FogMap ReadFogMap( int data, Region[] regions )
    {
        var group = ReadGroups().Find( g => g.Type == 0x48756d6e );
        Require( group.Stride >= 432 );
        var profiles = new Dictionary<int, FogProfile>();
        FogProfile Read( int offset )
        {
            if ( profiles.TryGetValue( offset, out var existing ) ) return existing;
            int p = Payload( offset, 28 );
            Require( (Big( p - 4 ) & 3) != 0 );
            int Short( int k ) => BinaryPrimitives.ReadInt16BigEndian( Slice( p + k, 2 ) );
            var rgb = Slice( p, 6 );
            var high = new FogValues( rgb[0], rgb[1], rgb[2], Short( 10 ), Short( 14 ) );
            var low = new FogValues( rgb[3], rgb[4], rgb[5], Short( 12 ), Short( 16 ) );
            var result = new FogProfile( high, low, Short( 18 ), Short( 20 ), BitConverter.Int32BitsToSingle( Big( p + 24 ) ) );
            profiles.Add( offset, result );
            return result;
        }
        var tags = new FogProfile[regions.Length];
        foreach ( var region in regions )
            if ( Array.IndexOf( region.Tags, 11 ) >= 0 ) tags[region.Id] = Read( region.Value( 11 ) );
        int player = Payload( group.Offset, 428 );
        Require( Big( player + 424 ) == 0 );
        return new( data, Read( Big( player + 420 ) ), tags );
    }

    internal sealed class FogView( int data, FogProfile initial, FogProfile[] regions )
    {
        FogProfile current = initial;
        FogProfile pending;
        float elapsed;
        internal bool Submerged { get; private set; }
        internal bool SuppressesFire( float eyeZ ) => current.SuppressesFire( eyeZ );

        // Call once per PC update when the player has a valid region.
        internal FogCommand Advance( int regionId, float eyeZ, double seconds )
        {
            var target = regions[regionId];
            if ( target != null && target != pending && (target != current || pending != null) )
            {
                if ( target.Duration > 0 )
                {
                    current = pending ?? current;
                    pending = target;
                    elapsed = 0;
                }
                else
                {
                    current = target;
                    pending = null;
                }
            }
            Submerged = current.SuppressesFire( eyeZ );
            var result = current.At( eyeZ );
            if ( pending != null )
            {
                double time = elapsed + seconds;
                elapsed = (float)time;
                float t = Math.Min( 1f, (float)(time / pending.Duration) );
                result = FogValues.Mix( result, pending.At( eyeZ ), t );
                if ( elapsed >= pending.Duration )
                {
                    current = pending;
                    pending = null;
                }
            }
            // A disabled command leaves the camera's previous far clip unchanged.
            if ( result.Thickness >= 1000 ) return default;
            return FogCommand.Convert( data, (int)result.R, (int)result.G, (int)result.B,
                (int)result.Thickness, 1000, result.Far );
        }
    }
}
