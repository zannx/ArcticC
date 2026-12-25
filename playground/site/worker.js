// Each browser tab has its own runtime. Terminating this worker also stops runaway programs.
try {
    const { dotnet } = await import('./_framework/dotnet.js');
    const runtime = await dotnet.create();
    const api = (await runtime.getAssemblyExports(runtime.getConfig().mainAssemblyName)).Playground;
    self.onmessage = ({ data }) => {
        try {
            if (data.type === 'highlight') {
                postMessage({type: 'tokens', revision: data.revision, spans: api.Highlight(data.source)});
            } else if (data.type === 'run') {
                postMessage({type: 'result', ...JSON.parse(api.Run(data.source, data.input))});
            } else if (data.type === 'check') {
                for (const [index, test] of data.cases.entries()) {
                    const result = JSON.parse(api.Run(data.source, test.input));
                    const passed = !result.Error && result.Output === test.output;
                    if (!passed || index === data.cases.length - 1) {
                        postMessage({type: 'result', ...result, check: {index, passed}});
                        break;
                    }
                }
            }
        } catch (error) {
            console.error(error);
            postMessage({type: 'failed'});
        }
    };
    postMessage({type: 'ready'});
} catch (error) {
    console.error(error);
    postMessage({type: 'unavailable'});
}
