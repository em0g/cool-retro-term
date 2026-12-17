// A Gaussian blur in one direction; two of them make the glow that the bloom adds.
// Upstream uses Qt's FastBlur for this.
in vec2 qt_TexCoord0;
out vec4 fragColor;

uniform sampler2D source;
uniform vec2 direction;   // one texel along the direction of the blur
uniform float sigma;
uniform float lod;         // the mipmap level to read the source at, when it is much larger

void main() {
    int taps = int(min(ceil(sigma * 2.5), 48.0));
    float twoSigma2 = 2.0 * sigma * sigma;
    vec4 sum = textureLod(source, qt_TexCoord0, lod);
    float total = 1.0;
    for (int i = 1; i <= taps; i++) {
        float w = exp(-float(i * i) / twoSigma2);
        vec2 d = direction * float(i);
        sum += (textureLod(source, qt_TexCoord0 + d, lod) + textureLod(source, qt_TexCoord0 - d, lod)) * w;
        total += 2.0 * w;
    }
    fragColor = sum / total;
}
