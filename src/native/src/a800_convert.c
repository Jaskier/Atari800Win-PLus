/* a800_convert.c — file-format converters for the GUI (Phase 7, item 34).
 *
 * ROM->CAR is done in C# (trivial header); these two wrap tested core/
 * frontend code: CompFile_DCMtoATR (Atari800/src/compfile.c) and the XFD
 * converter carried over from the Win32 frontend (Sources/Core/xfd2atr.c).
 */
#include <stdio.h>

#include "a800_net.h"
#include "compfile.h"
#include "xfd2atr.h"

/* Returns CompFile_DCMtoATR's success flag (1 ok, 0 failed; logs the reason
   through Log_print). */
A800_API int a800_convert_dcm2atr(const char *src, const char *dst)
{
	FILE *in = fopen(src, "rb");
	FILE *out;
	int ok;

	if (in == NULL)
		return 0;
	out = fopen(dst, "wb");
	if (out == NULL) {
		fclose(in);
		return 0;
	}
	ok = CompFile_DCMtoATR(in, out);
	fclose(in);
	fclose(out);
	return ok;
}

/* XFD conversion is a 3-step state machine (see xfd2atr.h): open, optionally
   ask the user for the boot-sector type when open returns QUERY_BOOT, convert,
   close. Paths are kept as-is here; the GUI drives the sequence. */
A800_API int a800_convert_xfd_open(const char *src)
{
	return XFD2ATR_Open((char *)src);
}

A800_API int a800_convert_xfd_convert(const char *dst, int boot_type)
{
	return XFD2ATR_Convert((char *)dst, boot_type);
}

A800_API void a800_convert_xfd_close(void)
{
	XFD2ATR_Close();
}
