// Starts SDL and makes the graphics device before any C# runs. Both wait for the browser, which Asyncify can do for C functions
// but not with C# on the stack. waits.txt lists the functions that can be on the stack then.
#include <emscripten.h>
#include <stdbool.h>
#include <stdint.h>

typedef struct SDL_GPUDevice SDL_GPUDevice;
bool SDL_Init(uint32_t flags);
bool SDL_SetHint(const char *name, const char *value);
const char *SDL_GetError(void);
SDL_GPUDevice *SDL_CreateGPUDevice(uint32_t formats, bool debug, const char *name);

EMSCRIPTEN_KEEPALIVE void *rose_make_device(int debug)
{
    if (!SDL_Init(0x20u | 0x4000u | 0x2000u)) return 0; // video, events, gamepads
    void *device = SDL_CreateGPUDevice(1u << 6, debug != 0, "webgpu");
    SDL_SetHint("SDL_EMSCRIPTEN_ASYNCIFY", "0"); // from here on, waiting would tear up C#'s stack
    return device;
}

EMSCRIPTEN_KEEPALIVE const char *rose_problem(void) { return SDL_GetError(); }

// SDL's C# bindings name these, which a C program would have. Nothing here calls them.
int SDL_AppInit(void **state, int count, char **values) { return 2; }
int SDL_AppIterate(void *state) { return 2; }
int SDL_AppEvent(void *state, void *event) { return 2; }
void SDL_AppQuit(void *state, int result) { }
int SDL_main(int count, char **values) { return 1; }
