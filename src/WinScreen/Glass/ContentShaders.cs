namespace WinScreen.Glass;

internal static class ContentShaders
{
    // Each channel flips, which turns ClearType's coloured fringes into the right ones for light text on dark. Then the
    // colour of the few pixels across is put back: grey text's fringes cancel there, so it stays crisp; coloured parts
    // flip their brightness and keep their colour. A white page becomes #191919 rather than black, as the filter kind
    // does; the rest is lifted in step.
    // Shared with views (PipShaders), whose Picture -> Dark is this same Dark.
    internal const string Flip = """
        float3 Turned(float3 c, float3 across) {
            float3 hue = across - dot(across, float3(0.3,0.59,0.11));
            float light = dot(c, float3(0.3,0.59,0.11));
            float coloured = smoothstep(0.04, 0.12, length(hue));
            return saturate(lerp(1 - c + 2 * hue, c + (1 - 2 * light), coloured));
        }
        float3 Flipped(float3 c, float3 across) { return 25.0 / 255 + Turned(c, across) * (1 - 25.0 / 255); }
        // Dark mode's own levels: what white becomes, what black becomes, and how far clearly coloured pixels go back
        // to their own colour. Greys (pages, text) always turn, so text stays readable at any setting. A colour kept
        // is lifted to at least middle brightness: dark blue link text kept as it was couldn't be read on the dark page.
        float3 Darkened(float3 c, float3 across, float page, float top, float keep) {
            float3 hue = across - dot(across, float3(0.3,0.59,0.11));
            float vivid = smoothstep(0.10, 0.30, length(hue));
            float3 kept = saturate(c * max(1, 0.45 / max(dot(c, float3(0.3,0.59,0.11)), 0.02)));
            return lerp(page + Turned(c, across) * (top - page), kept, keep * vivid);
        }

        """;

    // The page colour, as the passes below share it: kept on the card from frame to frame, so a change of page colour
    // needs a clear majority and the light and dark margins hold.
    private const string State = """
        struct PageState { float4 page; uint key; uint alreadyDark; uint light; uint known; };
        bool FlipsFor(PageState s, float mode) { return mode == 1 ? s.light != 0 : mode == 2 ? s.light == 0 : false; }

        """;

    // One 16x16 tile per group, one pixel per thread. Only group-shared arrays: per-thread arrays went to scratch
    // memory, which AMD's driver sets aside for the whole card (175 MB for each window). No shared counters either:
    // most pixels of a tile fall in one bin, and threads adding to one counter wait for each other. Each thread counts
    // one bin over one eighth of the tile instead.
    public const string Stats = """
        Texture2D<float4> source : register(t0);
        RWTexture2D<float4> tiles : register(u0);
        groupshared uint bins[256];
        groupshared float3 colors[256];
        groupshared float lights[256];
        groupshared uint partCount[256];
        groupshared float3 partSum[256];
        groupshared uint partFlat[8];
        [numthreads(16,16,1)]
        void Stats(uint3 group : SV_GroupID, uint3 local : SV_GroupThreadID, uint t : SV_GroupIndex) {
            float3 c = source.Load(int3(int2(group.xy) * 16 + int2(local.xy), 0)).rgb;
            float l = dot(c, float3(0.3,0.59,0.11));
            colors[t] = c;
            lights[t] = l;
            bins[t] = min(31, (uint)(l * 32));
            GroupMemoryBarrierWithGroupSync();
            uint bin = t & 31, slice = t >> 5, count = 0, flat = 0;
            float3 s = 0;
            [loop] for (uint i = slice * 32; i < slice * 32 + 32; i++) {
                if (bins[i] == bin) { count++; s += colors[i]; }
                // Neighbours in reading order, as one pass along the rows would see them.
                if (bin == 0 && i > 0 && abs(lights[i] - lights[i - 1]) < 0.006) flat++;
            }
            partCount[t] = count;
            partSum[t] = s;
            if (bin == 0) partFlat[slice] = flat;
            GroupMemoryBarrierWithGroupSync();
            if (t < 32) {
                uint total = 0;
                float3 sum = 0;
                [unroll] for (uint k = 0; k < 8; k++) { total += partCount[k * 32 + t]; sum += partSum[k * 32 + t]; }
                partCount[t] = total;
                partSum[t] = sum;
            }
            GroupMemoryBarrierWithGroupSync();
            if (t == 0) {
                uint best = 0, used = 0, flats = 0;
                [loop] for (uint j = 0; j < 32; j++) { if (partCount[j] > partCount[best]) best = j; if (partCount[j] >= 3) used++; }
                [unroll] for (uint f = 0; f < 8; f++) flats += partFlat[f];
                bool picture = partCount[best] / 256.0 < 0.42 && flats < 120 && used >= 7;
                tiles[group.xy] = float4(partSum[best] / max(1, partCount[best]), picture ? 2 : 0);
            }
        }
        """;

    // The page: the most common tile colour (by 15-bit key; a tie goes to the first tile in reading order), kept until
    // another has more than a third more tiles, averaged over its tiles that aren't busy. Only the tiles of the part the
    // window shows count. One group.
    public const string Page = State + """
        Texture2D<float4> tiles : register(t0);
        RWStructuredBuffer<uint> counts : register(u0);
        RWStructuredBuffer<PageState> state : register(u1);
        cbuffer Grid : register(b0) { uint4 grid; uint4 part; };
        groupshared uint bestCount[1024];
        groupshared uint bestFirst[1024];
        groupshared uint bestKey[1024];
        groupshared float4 total[1024];
        groupshared uint chosen;
        uint KeyOf(float3 c) { uint3 q = (uint3)(saturate(c) * 31); return q.r << 10 | q.g << 5 | q.b; }
        float4 TileAt(uint i) { return tiles.Load(int3(i % grid.x, i / grid.x, 0)); }
        bool Used(uint i) { uint x = i % grid.x, y = i / grid.x; return x >= part.x && x < part.z && y >= part.y && y < part.w; }
        [numthreads(1024,1,1)]
        void Page(uint t : SV_GroupIndex) {
            uint n = grid.x * grid.y;
            [loop] for (uint i = t; i < 32768; i += 1024) { counts[i] = 0; counts[32768 + i] = 0xffffffff; }
            AllMemoryBarrierWithGroupSync();
            [loop] for (uint j = t; j < n; j += 1024) {
                if (!Used(j)) continue;
                uint k = KeyOf(TileAt(j).rgb);
                InterlockedAdd(counts[k], 1);
                InterlockedMin(counts[32768 + k], j);
            }
            AllMemoryBarrierWithGroupSync();
            uint bc = 0, bf = 0xffffffff, bk = 0;
            [loop] for (uint b = t; b < 32768; b += 1024) {
                uint c = counts[b], f = counts[32768 + b];
                if (c > bc || (c == bc && c > 0 && f < bf)) { bc = c; bf = f; bk = b; }
            }
            bestCount[t] = bc; bestFirst[t] = bf; bestKey[t] = bk;
            GroupMemoryBarrierWithGroupSync();
            [unroll] for (uint s = 512; s > 0; s >>= 1) {
                if (t < s && (bestCount[t + s] > bestCount[t] || (bestCount[t + s] == bestCount[t] && bestFirst[t + s] < bestFirst[t]))) {
                    bestCount[t] = bestCount[t + s]; bestFirst[t] = bestFirst[t + s]; bestKey[t] = bestKey[t + s];
                }
                GroupMemoryBarrierWithGroupSync();
            }
            if (t == 0) {
                PageState old = state[0];
                chosen = old.known != 0 && !(counts[old.key] < bestCount[0] * 0.75) ? old.key : bestKey[0];
            }
            GroupMemoryBarrierWithGroupSync();
            float4 own = 0;
            [loop] for (uint m = t; m < n; m += 1024) {
                float4 c = TileAt(m);
                if (c.a < 1.5 && Used(m) && KeyOf(c.rgb) == chosen) own += float4(c.rgb, 1);
            }
            total[t] = own;
            GroupMemoryBarrierWithGroupSync();
            [unroll] for (uint r = 512; r > 0; r >>= 1) {
                if (t < r) total[t] += total[t + r];
                GroupMemoryBarrierWithGroupSync();
            }
            if (t == 0) {
                PageState old = state[0];
                float3 page = total[0].w > 0 ? total[0].rgb / total[0].w : float3(chosen >> 10 & 31, chosen >> 5 & 31, chosen & 31) / 31.0;
                float light = dot(page, float3(0.3,0.59,0.11));
                PageState now;
                now.page = float4(page, 1);
                now.key = chosen;
                // The margins keep a mid-grey page from switching back and forth.
                now.alreadyDark = old.alreadyDark != 0 ? light < 0.3 : light < 0.2;
                now.light = old.light != 0 ? light > 0.45 : light > 0.55;
                now.known = 1;
                state[0] = now;
            }
        }
        """;

    // How far each pixel is from the page colour, as the text shadow weighs it: worked out once per pixel instead of once
    // for every pixel within the shadow's reach. Also the most of each 8x8 block, so the shadow can pass over empty ones.
    public const string Edges = State + """
        Texture2D<float4> source : register(t0);
        StructuredBuffer<PageState> state : register(t1);
        RWTexture2D<float> edges : register(u0);
        RWTexture2D<float> blocks : register(u1);
        groupshared float part[256];
        [numthreads(16,16,1)]
        void Edges(uint3 id : SV_DispatchThreadID, uint3 local : SV_GroupThreadID, uint t : SV_GroupIndex) {
            uint w, h; edges.GetDimensions(w, h);
            bool inside = id.x < w && id.y < h;
            float e = inside ? smoothstep(0.18, 0.45, length(source.Load(int3(id.xy, 0)).rgb - state[0].page.rgb)) : 0;
            if (inside) edges[id.xy] = e;
            part[t] = e;
            GroupMemoryBarrierWithGroupSync();
            if ((local.x & 7) == 0 && (local.y & 7) == 0) {
                float most = 0;
                [loop] for (uint y = 0; y < 8; y++) [loop] for (uint x = 0; x < 8; x++) most = max(most, part[(local.y + y) * 16 + local.x + x]);
                uint bw, bh; blocks.GetDimensions(bw, bh);
                uint2 block = id.xy / 8;
                if (block.x < bw && block.y < bh) blocks[block] = most;
            }
        }
        """;

    // The window as Glass draws it, over a picture or video frame. Outside the picture, the page colour.
    public const string Backdrop = Flip + State + """
        Texture2D<float4> layer : register(t0);
        Texture2D<float4> picture : register(t1);
        StructuredBuffer<PageState> state : register(t2);
        SamplerState edge : register(s0);
        SamplerState repeat : register(s1);
        RWTexture2D<float4> output : register(u0);
        cbuffer Place : register(b0) { float4 place; float4 how; float4 text; };
        [numthreads(16,16,1)]
        void Backdrop(uint3 id : SV_DispatchThreadID) {
            uint ow, oh; output.GetDimensions(ow, oh);
            if (id.x >= ow || id.y >= oh) return;
            float4 l = layer.Load(int3(id.xy,0));
            float2 uv = (float2(id.xy) + 0.5 - place.xy) / place.zw;
            PageState s = state[0];
            // Light or dark text flipped the page, so the colour around the picture is the flipped one too.
            float3 p = FlipsFor(s, text.x) ? Flipped(s.page.rgb, s.page.rgb) : s.page.rgb;
            // how.z darkens the picture, never the page around it.
            if (how.x > 0.5) p = picture.SampleLevel(repeat, uv, 0).rgb * how.z;
            else if (all(uv >= 0) && all(uv <= 1)) p = picture.SampleLevel(edge, uv, how.y).rgb * how.z;
            output[id.xy] = float4(l.rgb + p * (1 - l.a), 1);
        }
        """;

    public const string Composite = Flip + State + """
        Texture2D<float4> source : register(t0);
        StructuredBuffer<PageState> state : register(t1);
        Texture2D<float> edges : register(t2);
        Texture2D<float> blocks : register(t3);
        RWTexture2D<float4> output : register(u0);
        cbuffer Options : register(b0) { float4 levels; float4 mode; float4 text; float4 areas[8]; };
        float3 Across(int2 at, uint ow, uint oh) {
            float3 across = 0;
            for (int k = -2; k <= 2; k++) across += source.Load(int3(clamp(int2(at.x + k, at.y), int2(0,0), int2(ow - 1, oh - 1)), 0)).rgb;
            return across / 5;
        }
        [numthreads(16,16,1)]
        void Composite(uint3 id : SV_DispatchThreadID) {
            uint ow, oh; output.GetDimensions(ow, oh);
            if (id.x >= ow || id.y >= oh) return;
            float3 c = source.Load(int3(id.xy,0)).rgb;
            // Areas marked to keep (left, top, right, bottom, in the window's pixels) are shown as they are.
            for (uint a = 0; a < (uint)mode.z; a++) {
                float4 r = areas[a];
                if (id.x >= r.x && id.y >= r.y && id.x < r.z && id.y < r.w) { output[id.xy] = float4(c, 1); return; }
            }
            PageState s = state[0];
            float3 page = s.page.rgb;
            float4 result;
            // Each pixel by itself, never by a guess at what is a picture: guesses changed from frame to frame as a
            // page scrolled, and parts of a picture flipped or went solid black.
            if (mode.x == 2 && mode.y == 1 && s.alreadyDark != 0) {
                result = float4(c, 1);
            } else if (mode.x == 2) {
                result = float4(Darkened(c, Across(int2(id.xy), ow, oh), levels.x, levels.y, levels.z), 1);
            } else if (mode.x == 1) {
                // Plain Glass: only the page colour itself is see-through, as the colour-key kind does it. The page
                // colour here is an average, so it is matched to within about 2/255.
                result = length(c - page) < 0.008 ? float4(0, 0, 0, 0) : float4(c, 1);
            } else {
                float away = length(c - page);
                // levels.z narrows the colours that fade: at 1, the band reaches 0.30; lower keeps pictures solid,
                // and higher, up to 6.5, takes in every colour.
                // Below 0.1 the fully faded part narrows too, so at 0.01 only the page colour itself fades.
                float start = 0.03 * min(1, levels.z * 10);
                float d = smoothstep(start, start + 0.27 * levels.z, away);
                // Flipping keeps each colour's distance from the page, so what fades and the halo are worked out
                // before it.
                float3 shownPage = page, shown = c;
                if (FlipsFor(s, text.x)) {
                    shownPage = Flipped(page, page);
                    shown = Flipped(c, Across(int2(id.xy), ow, oh));
                }
                float3 ink = d > 0.001 ? saturate((shown - (1 - d) * shownPage) / d) : shown;
                // Text keeps a halo of the page colour: dark text on a light page sat right on whatever was behind,
                // often dark, and couldn't be read. levels.w is how solid it gets (0 for none), mode.w how many
                // pixels it reaches, fading with the distance: round, as two passes (across, then down) made it square
                // enough that text recognition read through Glass less well. At 3 pixels it is the halo Glass always had.
                float halo = 0;
                // Only strong contrast, as text has, makes a halo: a panel's faint border doesn't. A pixel that keeps
                // its colour fully (d of 1) or a page at 0.9 or more never shows it, so those skip its reads.
                // Exact, with two shortcuts: blocks with nothing in them, and pixels beyond reach, weigh nothing; and
                // the halo counts fully from 0.45 on (the smoothstep below), so a pixel stops looking once it has that.
                if (levels.w > 0 && d < 1 && levels.x < 0.9) {
                    int reach = (int)ceil(mode.w);
                    float far = mode.w + 1;
                    int2 at = int2(id.xy), last = int2(ow - 1, oh - 1);
                    int2 from = max(at - reach, 0), to = min(at + reach, last);
                    // A short reach reads its disc straight away: the blocks cost more than they save there.
                    if (reach <= 4) {
                        [loop] for (int py = from.y; py <= to.y && halo < 0.45; py++) {
                            int dy = py - at.y, span = min(reach, (int)floor(sqrt(max(0, far * far - dy * dy))));
                            [loop] for (int px = max(at.x - span, 0); px <= min(at.x + span, last.x); px++)
                                halo = max(halo, edges.Load(int3(px, py, 0)) * saturate(1 - length(float2(px - at.x, dy)) / far));
                        }
                    }
                    else [loop] for (int by = from.y / 8; by <= to.y / 8 && halo < 0.45; by++) {
                        [loop] for (int bx = from.x / 8; bx <= to.x / 8 && halo < 0.45; bx++) {
                            if (blocks.Load(int3(bx, by, 0)) <= 0) continue;
                            int2 lo = int2(bx, by) * 8, hi = lo + 7;
                            if (length(float2(max(max(lo - at, at - hi), 0))) >= far) continue;
                            int2 a0 = max(lo, from), a1 = min(hi, to);
                            [loop] for (int y = a0.y; y <= a1.y; y++) [loop] for (int x = a0.x; x <= a1.x; x++) {
                                float distance = length(float2(x - at.x, y - at.y));
                                if (distance < far) halo = max(halo, edges.Load(int3(x, y, 0)) * (1 - distance / far));
                            }
                        }
                    }
                }
                float under = lerp(levels.x, lerp(levels.x, max(levels.x, 0.9), levels.w), smoothstep(0.0, 0.45, halo));
                float alpha = lerp(under, levels.y, d);
                result = float4(lerp(shownPage * under, ink * levels.y, d), alpha);
            }
            output[id.xy] = result;
        }
        """;
}
