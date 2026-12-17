// Copies a texture; the filter of the texture decides how it is scaled.
in vec2 qt_TexCoord0;
out vec4 fragColor;
uniform sampler2D source;

void main() {
    fragColor = texture(source, qt_TexCoord0);
}
