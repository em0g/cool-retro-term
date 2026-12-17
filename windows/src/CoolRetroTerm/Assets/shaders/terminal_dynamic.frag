// Ported from cool-retro-term app/shaders/terminal_dynamic.frag
// Copyright (c) 2013-2026 Filippo Scognamiglio, GPL-3.0-or-later.
// Changes for the Windows port: GLSL 3.30, plain uniforms instead of Qt's uniform block;
// the variants are chosen with the same #defines, set when the program is built.
#ifndef CRT_RASTER_MODE
#define CRT_RASTER_MODE 0
#endif
#ifndef CRT_BURN_IN
#define CRT_BURN_IN 1
#endif
#ifndef CRT_DISPLAY_FRAME
#define CRT_DISPLAY_FRAME 1
#endif
#ifndef CRT_CHROMA
#define CRT_CHROMA 1
#endif

in vec2 qt_TexCoord0;
in float vBrightness;
in float vDistortionScale;
in float vDistortionFreq;

out vec4 fragColor;

uniform float qt_Opacity;
uniform float time;
uniform vec4 fontColor;
uniform vec4 backgroundColor;
uniform vec2 virtualResolution;
uniform float rasterizationIntensity;
uniform float burnInLastUpdate;
uniform float burnInTime;
uniform float burnIn;
uniform float staticNoise;
uniform float screenCurvature;
uniform float glowingLine;
uniform float chromaColor;
uniform vec2 jitterDisplacement;
uniform float jitter;
uniform float horizontalSync;
uniform float horizontalSyncStrength;
uniform float flickering;
uniform vec2 scaleNoiseSize;
uniform float frameShininess;
uniform float frameSize;
uniform float bloom;

uniform sampler2D noiseSource;
uniform sampler2D screenBuffer;
uniform sampler2D burnInSource;
uniform sampler2D frameSource;

float min2(vec2 v) { return min(v.x, v.y); }
float prod2(vec2 v) { return v.x * v.y; }
float sum2(vec2 v) { return v.x + v.y; }
float rgb2grey(vec3 v) { return dot(v, vec3(0.21, 0.72, 0.04)); }

vec2 distortCoordinates(vec2 coords){
    vec2 paddedCoords = coords * (vec2(1.0) + frameSize * 2.0) - frameSize;
    vec2 cc = (paddedCoords - vec2(0.5));
    float dist = dot(cc, cc) * screenCurvature;
    return (paddedCoords + cc * (1.0 + dist) * dist);
}

vec3 applyRasterization(vec2 screenCoords, vec3 texel, vec2 virtualRes, float intensity) {
#if CRT_RASTER_MODE == 0 || CRT_RASTER_MODE == 4
    return texel;
#else
    if (intensity <= 0.0) {
        return texel;
    }

    const float INTENSITY = 0.30;
    const float BRIGHTBOOST = 0.30;

#if CRT_RASTER_MODE == 1
    vec3 pixelHigh = ((1.0 + BRIGHTBOOST) - (0.2 * texel)) * texel;
    vec3 pixelLow  = ((1.0 - INTENSITY) + (0.1 * texel)) * texel;

    vec2 coords = fract(screenCoords * virtualRes) * 2.0 - vec2(1.0);
    float mask = 1.0 - abs(coords.y);

    vec3 rasterizationColor = mix(pixelLow, pixelHigh, mask);
    return mix(texel, rasterizationColor, intensity);
#elif CRT_RASTER_MODE == 2
    vec3 pixelHigh = ((1.0 + BRIGHTBOOST) - (0.2 * texel)) * texel;
    vec3 pixelLow  = ((1.0 - INTENSITY) + (0.1 * texel)) * texel;

    vec2 coords = fract(screenCoords * virtualRes) * 2.0 - vec2(1.0);
    coords = coords * coords;
    float mask = 1.0 - coords.x - coords.y;

    vec3 rasterizationColor = mix(pixelLow, pixelHigh, mask);
    return mix(texel, rasterizationColor, intensity);
#elif CRT_RASTER_MODE == 3
    const float SUBPIXELS = 3.0;
    vec3 offsets = vec3(3.141592654) * vec3(0.5, 0.5 - 2.0 / 3.0, 0.5 - 4.0 / 3.0);

    vec2 omega = vec2(3.141592654) * vec2(2.0) * virtualRes;
    vec2 angle = screenCoords * omega;
    vec3 xfactors = (SUBPIXELS + sin(angle.x + offsets)) / (SUBPIXELS + 1.0);

    vec3 result = texel * xfactors;
    vec3 pixelHigh = ((1.0 + BRIGHTBOOST) - (0.2 * result)) * result;
    vec3 pixelLow  = ((1.0 - INTENSITY) + (0.1 * result)) * result;

    vec2 coords = fract(screenCoords * virtualRes) * 2.0 - vec2(1.0);
    float mask = 1.0 - abs(coords.y);

    vec3 rasterizationColor = mix(pixelLow, pixelHigh, mask);
    return mix(texel, rasterizationColor, intensity);
#else
    return texel;
#endif
#endif
}

float randomPass(vec2 coords){
    return fract(smoothstep(-120.0, 0.0, coords.y - (virtualResolution.y + 120.0) * fract(time * 0.15)));
}

vec3 convertWithChroma(vec3 inColor) {
#if CRT_CHROMA == 1
    float grey = rgb2grey(inColor);
    float denom = max(grey, 0.0001);
    vec3 foregroundColor = mix(fontColor.rgb, inColor * fontColor.rgb / denom, chromaColor);
    return mix(backgroundColor.rgb, foregroundColor, grey);
#else
    return mix(backgroundColor.rgb, fontColor.rgb, rgb2grey(inColor));
#endif
}

void main() {
    vec2 cc = vec2(0.5) - qt_TexCoord0;
    float distance = length(cc);

    vec2 staticCoords = distortCoordinates(qt_TexCoord0);
    vec2 coords = qt_TexCoord0;

    float dst = sin((coords.y + time) * vDistortionFreq);
    coords.x += dst * vDistortionScale;

    vec4 noiseTexel = texture(noiseSource, scaleNoiseSize * coords + vec2(fract(time / 0.051), fract(time / 0.237)));

    vec2 txt_coords = coords + (noiseTexel.ba - vec2(0.5)) * jitterDisplacement * jitter;

    float color = 0.0001;
    color += noiseTexel.a * staticNoise * (1.0 - distance * 1.3);
    color += randomPass(coords * virtualResolution) * glowingLine;

#if CRT_DISPLAY_FRAME == 1
    vec4 frameColor = texture(frameSource, qt_TexCoord0);
    color *= (1.0 - frameColor.a);
#endif

    vec3 txt_color = texture(screenBuffer, txt_coords).rgb;
    float bloomScale = 1.0 + max(bloom, 0.0);
    txt_color *= bloomScale;

#if CRT_BURN_IN == 1
    vec4 txt_blur = texture(burnInSource, staticCoords);
    float blurDecay = clamp((time - burnInLastUpdate) * burnInTime, 0.0, 1.0);
    vec3 burnInColor = 0.65 * (txt_blur.rgb - vec3(blurDecay)) * (1.0 - txt_blur.a);
    txt_color = max(txt_color, burnInColor);
#endif

    txt_color += vec3(color);
    txt_color = applyRasterization(staticCoords, txt_color, virtualResolution, rasterizationIntensity);

    vec3 finalColor = convertWithChroma(txt_color);
    float brightness = mix(1.0, vBrightness, step(0.0, flickering));
    finalColor *= brightness;

#if CRT_DISPLAY_FRAME == 1
    finalColor = mix(finalColor, frameColor.rgb, frameColor.a);
#endif

    fragColor = vec4(finalColor, qt_Opacity);
}
