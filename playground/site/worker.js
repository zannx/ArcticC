// Each browser tab has its own runtime. Terminating this worker also stops runaway programs.
try {
    const { dotnet } = await import('./_framework/dotnet.js');
    const runtime = await dotnet.create();
    const api = (await runtime.getAssemblyExports(runtime.getConfig().mainAssemblyName)).Playground;
    self.onmessage = ({ data }) => {
        try {
            if (data.type === 'export') {
                try {
                    const bytes = api.Export(data.source, data.kit);
                    postMessage({type:'download', bytes}, [bytes.buffer]);
                } catch (problem) {
                    postMessage({type:'export-error', message:String(problem.message).split('\n')[0]});
                }
            } else if (data.type === 'archive') {
                try {
                    if (data.bytes) {
                        postMessage({type:'opened', files:JSON.parse(api.UnpackProject(data.bytes))});
                    } else {
                        const bytes = api.PackProject(JSON.stringify(data.files));
                        postMessage({type:'packed', bytes}, [bytes.buffer]);
                    }
                } catch {
                    postMessage({type:'archive-error'});
                }
            } else if (data.type === 'flight') {
                const frame = api.StepFlight(data.ms, data.left, data.right, data.reset);
                postMessage({type: 'frame', frame: JSON.parse(frame)});
            } else if (data.type === 'highlight') {
                postMessage({type: 'tokens', revision: data.revision, spans: api.Highlight(data.source)});
            } else if (data.type === 'run') {
                const result = data.files ? api.RunProject(JSON.stringify(data.files), data.input)
                    : api.Run(data.source, data.input);
                postMessage({type: 'result', ...JSON.parse(result)});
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
