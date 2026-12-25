// Linked into Linux Native AOT server builds (RoseGlibcCompat in Directory.Build.targets).
// glibc 2.38 gave fmod and fmodf (the C# % on double and float) new symbol versions, so a server built on a
// current distro would refuse to start on glibc 2.36 (Debian 12, Raspberry Pi OS Bookworm). These bind them to
// their original versions instead; everything else the server links needs glibc 2.34 at most, which
// scripts/publish-server.sh checks.
//
// The wrappers are hidden: the server's own calls bind to them at link time, while the versioned calls inside
// resolve to glibc. Exported, they would also capture those calls at run time and loop forever.
#if defined(__x86_64__)
#define ROSE_LIBM_BASE "GLIBC_2.2.5"
#elif defined(__aarch64__)
#define ROSE_LIBM_BASE "GLIBC_2.17"
#else
#error "glibc-compat.c: add the original libm symbol version for this architecture"
#endif

__asm__(".symver rose_fmod_original, fmod@" ROSE_LIBM_BASE);
__asm__(".symver rose_fmodf_original, fmodf@" ROSE_LIBM_BASE);

double rose_fmod_original(double x, double y);
float rose_fmodf_original(float x, float y);

__attribute__((visibility("hidden"))) double fmod(double x, double y) { return rose_fmod_original(x, y); }
__attribute__((visibility("hidden"))) float fmodf(float x, float y) { return rose_fmodf_original(x, y); }
