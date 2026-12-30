/* Writes what the C version makes of a file of texts, for tests/Kanti.Tts.Tests/Data. In a checkout of kanti-tts:
 *   cc -O3 -std=c99 -fsigned-char -ffp-contract=off -Iengine '-DKT_WEIGHTS="kt_weights.h"' reference.c engine/kt.c engine/g2p.c -o reference -lm
 *   reference ids texts.txt > texts.expected.txt
 *   reference pcm sounds.txt 1 1000003 > sounds.expected.txt
 * PhonemeTests.cs has its expected strings from `reference ipa FILE`. sentences.expected.txt is from the program of the C version:
 *   cc -O3 -std=c99 -fsigned-char -ffp-contract=off -Iengine '-DKT_WEIGHTS="kt_weights.h"' kanti.c engine/kt.c engine/g2p.c -o kanti -lm
 *   kanti --lines sentences.txt > sentences.expected.txt */
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "kt.h"
#include "g2p.h"
static void sum(const int16_t *pcm, int n, void *user) { uint32_t *s = user; for (int i = 0; i < n; i++) { uint16_t v = (uint16_t)pcm[i]; *s = (*s ^ (v & 255u)) * 16777619u; *s = (*s ^ (v >> 8)) * 16777619u; } }
/* reference ids FILE            n and checksum of the phonemes of every line
 * reference pcm FILE SEED STEP  samples and checksum of every line, with seeds SEED, SEED + STEP, ...
 * reference ipa FILE            the phonemes of every line in IPA */
int main(int c, char **v) {
    FILE *in = fopen(v[2], "rb"); static char line[8192 + 64]; uint32_t seed = c > 3 ? (uint32_t)strtoul(v[3], 0, 0) : 0, step = c > 4 ? (uint32_t)strtoul(v[4], 0, 0) : 0;
    while (memset(line, 0, sizeof line), fgets(line, 8192, in)) {       /* zeros behind the text: what stands there must not matter */
        line[strcspn(line, "\n")] = 0; uint32_t s = 2166136261u;
        if (!strcmp(v[1], "ipa")) { static uint8_t ids[1024]; static char ipa[4096]; esp_g2p_ids_to_utf8(ids, esp_g2p_text_to_ids(line, ids, 1024, NULL), ipa, sizeof ipa); puts(ipa); }
        else if (v[1][0] == 'i') { static uint8_t ids[1024]; int n = esp_g2p_text_to_ids(line, ids, 1024, NULL); for (int i = 0; i < n; i++) s = (s ^ ids[i]) * 16777619u; printf("%d %u\n", n, s); }
        else { int n = kt_say(line, seed, sum, &s); printf("%d %u\n", n, s); seed += step; }
    }
    return 0;
}
