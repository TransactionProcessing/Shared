(() => {
    const toast = message => {
        const node = document.getElementById("toast");
        if (!node) return;
        document.getElementById("toast-text").textContent = message;
        node.hidden = false;
        window.clearTimeout(window.configurationToastTimer);
        window.configurationToastTimer = window.setTimeout(() => node.hidden = true, 3500);
    };
    const modal = id => document.getElementById(id);
    let modalTrigger = null;
    document.addEventListener("click", event => {
        const target = event.target.closest("button, a");
        if (!target) return;
        if (target.dataset.open) {
            const dialog = modal(target.dataset.open);
            modalTrigger = target;
            dialog.hidden = false;
            dialog.querySelector("input, select, textarea, button:not(.modal-close)")?.focus();
        }
        if (target.hasAttribute("data-close-modal")) {
            target.closest(".modal-backdrop").hidden = true;
            modalTrigger?.focus();
        }
        if (target.hasAttribute("data-hide-toast")) document.getElementById("toast").hidden = true;
        if (target.dataset.toast) toast(target.dataset.toast);
    });
    document.addEventListener("keydown", event => {
        if (event.key === "Escape") {
            const dialog = document.querySelector(".modal-backdrop:not([hidden])");
            if (dialog) {
                dialog.hidden = true;
                if (dialog.id === "key-reveal-modal") document.getElementById("one-time-key-value").textContent = "";
                modalTrigger?.focus();
            }
        }
        if (event.key === "Tab") {
            const dialog = document.querySelector(".modal-backdrop:not([hidden])");
            if (!dialog) return;
            const focusable = [...dialog.querySelectorAll("button:not([disabled]), input:not([disabled]), select:not([disabled]), textarea:not([disabled]), a[href]")];
            if (!focusable.length) return;
            const first = focusable[0], last = focusable[focusable.length - 1];
            if (event.shiftKey && document.activeElement === first) { event.preventDefault(); last.focus(); }
            else if (!event.shiftKey && document.activeElement === last) { event.preventDefault(); first.focus(); }
        }
    });
})();
(() => {
    const reviewMode = document.querySelector(".app-frame")?.dataset.reviewMode === "true";
    const freshStartMode = document.querySelector(".app-frame")?.dataset.freshStart === "true";
    const reviewNote = document.querySelector("[data-review-only]");
    if (reviewNote && reviewMode) reviewNote.hidden = false;
    const resetReviewButton = document.getElementById("reset-review-data");
    if (resetReviewButton && !reviewMode) resetReviewButton.hidden = true;
    const notify = message => {
        const node = document.getElementById("toast");
        if (!node) return;
        document.getElementById("toast-text").textContent = message;
        node.hidden = false;
        clearTimeout(window.adminToastTimer);
        window.adminToastTimer = setTimeout(() => node.hidden = true, 4500);
    };
    const api = async (url, options = {}) => {
        const response = await fetch(url, { credentials: "same-origin", ...options, headers: { "Content-Type": "application/json", ...(options.headers || {}) } });
        if (response.status === 401) {
            location.href = "/Login?returnUrl=" + encodeURIComponent(location.pathname + location.search);
            throw new Error("Sign in to continue.");
        }
        if (!response.ok) {
            let message = "Request failed (" + response.status + ").";
            try { const problem = await response.json(); message = problem.detail || problem.error || message; } catch { }
            throw new Error(message);
        }
        return response.status === 204 ? null : response.json();
    };
    const esc = value => String(value ?? "").replace(/[&<>"']/g, ch => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[ch]));
    const safeRecord = value => {
        const result = Object.create(null);
        if (value && typeof value === "object" && !Array.isArray(value)) {
            for (const key of Object.keys(value)) result[key] = value[key];
        }
        return result;
    };
    const parseAppSettingsJson = source => {
        let output = "", inString = false, escaped = false;
        for (let index = 0; index < source.length; index++) {
            const current = source[index], next = source[index + 1];
            if (inString) {
                output += current;
                if (escaped) escaped = false;
                else if (current === "\\") escaped = true;
                else if (current === '"') inString = false;
                continue;
            }
            if (current === '"') { inString = true; output += current; continue; }
            if (current === "/" && next === "/") {
                index += 2;
                while (index < source.length && source[index] !== "\n" && source[index] !== "\r") index++;
                if (index < source.length) output += source[index];
                continue;
            }
            if (current === "/" && next === "*") {
                const end = source.indexOf("*/", index + 2);
                if (end < 0) throw new Error("Unterminated block comment.");
                const comment = source.slice(index, end + 2);
                output += comment.replace(/[^\r\n]/g, " ");
                index = end + 1;
                continue;
            }
            if (current === ",") {
                let lookahead = index + 1;
                while (/\s/.test(source[lookahead] || "")) lookahead++;
                if (source[lookahead] === "}" || source[lookahead] === "]") continue;
            }
            output += current;
        }
        let normalized = "", parsingString = false, parsingEscape = false;
        for (let index = 0; index < output.length; index++) {
            const current = output[index];
            if (parsingString) {
                normalized += current;
                if (parsingEscape) parsingEscape = false;
                else if (current === "\\") parsingEscape = true;
                else if (current === '"') parsingString = false;
                continue;
            }
            if (current === '"') { parsingString = true; normalized += current; continue; }
            if (current === ",") {
                let lookahead = index + 1;
                while (/\s/.test(output[lookahead] || "")) lookahead++;
                if (output[lookahead] === "}" || output[lookahead] === "]") continue;
            }
            normalized += current;
        }
        return JSON.parse(normalized);
    };
    if(!reviewMode){api("/api/v1/admin/me").then(result=>{
        const name=String(result.user||"Operator"),initials=name.split(/\s+/).slice(0,2).map(part=>part.charAt(0).toUpperCase()).join("");
        const label=document.getElementById("operator-name"),avatar=document.getElementById("operator-avatar"),topAvatar=document.getElementById("top-operator-avatar");
        if(label)label.textContent=name;if(avatar)avatar.textContent=initials;if(topAvatar)topAvatar.textContent=initials;
    }).catch(()=>{});}
    const reviewStorageKey = "configuration-service-review-state-" + (freshStartMode ? "fresh" : "sample");
    const defaultReviewServices = freshStartMode ? [] : [{serviceId:"TransactionProcessor",displayName:"Transaction Processor",enabled:true},{serviceId:"FileProcessor",displayName:"File Processor",enabled:true}];
    const defaultReviewLayers = freshStartMode ? [] : [{id:"sample-shared",name:"Shared defaults",scope:"shared",enabled:true,jsonDocument:JSON.stringify({Logging:{LogLevel:{Default:"Information"}},Features:{RetryEnabled:true}})}];
    const readReviewState = () => {
        try {
            const state = JSON.parse(localStorage.getItem(reviewStorageKey)) || {};
            return { services: Array.isArray(state.services) ? state.services : defaultReviewServices, imports: Array.isArray(state.imports) ? state.imports : [], sharedLayers: Array.isArray(state.sharedLayers) ? state.sharedLayers : defaultReviewLayers, serviceLayers: safeRecord(state.serviceLayers), configurations: safeRecord(state.configurations), published: safeRecord(state.published), revisions: safeRecord(state.revisions), revisionHistory: safeRecord(state.revisionHistory), audit: Array.isArray(state.audit) ? state.audit : [], keys: Array.isArray(state.keys) ? state.keys : [] };
        } catch { return { services: defaultReviewServices, imports: [], sharedLayers: defaultReviewLayers, serviceLayers: safeRecord(), configurations: safeRecord(), published: safeRecord(), revisions: safeRecord(), revisionHistory: safeRecord(), audit: [], keys: [] }; }
    };
    const writeReviewState = state => localStorage.setItem(reviewStorageKey, JSON.stringify(state));
    const mergeObjects = (lower, higher) => {
        const result = Object.assign(Object.create(null), lower);
        for (const [key, value] of Object.entries(higher || {})) {
            result[key] = value && typeof value === "object" && !Array.isArray(value) && result[key] && typeof result[key] === "object" && !Array.isArray(result[key])
                ? mergeObjects(result[key], value)
                : value;
        }
        return result;
    };
    const configurationPage = document.querySelector(".configuration-page");
    if (configurationPage) {
        configurationPage.innerHTML = '<div class="page-heading"><div><div class="eyebrow">SERVICE CONFIGURATION</div><h1>Service configuration</h1><p>Maintain a base appsettings.json and an environment override for each service.</p></div><div class="config-header-actions"><button id="config-show-effective" class="btn secondary" type="button" data-open="effective-config-modal" disabled>Effective config</button><button id="config-publish" class="btn primary" type="button" data-open="config-publish-modal" disabled>Publish configuration ↑</button></div></div><div class="config-toolbar"><label class="field-label" for="config-service">Service<select id="config-service"><option>Loading services…</option></select></label><span id="config-environment" class="status-chip">Environment: —</span><span id="config-revision" class="status-chip archived">Loading status…</span></div><div class="shared-impact service-config-impact"><span class="impact-icon">▤</span><div><strong>Service-specific configuration</strong><p>Shared layers apply first. Use the arrows to set precedence between service layers; lower rows override higher rows.</p></div><span id="config-layer-count" class="status-chip">—</span></div><div class="shared-editor-layout service-config-layout"><section class="panel shared-layers-panel"><div class="list-heading"><div><strong>Service layers</strong><span id="service-layer-count">2</span></div></div><div id="config-layer-list" class="shared-layer-list"><p class="shared-empty">Loading service layers…</p></div></section><section class="panel shared-editor-panel"><div class="shared-editor-heading"><div><div class="eyebrow">DRAFT LAYER</div><h2 id="config-layer-name">Select a service layer</h2><p id="config-layer-summary">Select a layer to edit its appsettings JSON.</p></div><span id="config-layer-status" class="status-chip healthy">—</span></div><label class="shared-json-label" for="config-json">Configuration JSON</label><textarea id="config-json" class="shared-json-editor" spellcheck="false" aria-describedby="config-json-help"></textarea><p id="config-json-help" class="field-help">Enter an appsettings JSON object. Comments and trailing commas are supported.</p><div id="config-error" class="config-error" role="alert" hidden></div><div class="shared-editor-actions"><span id="config-save-status"><i class="green-dot"></i> Draft loaded</span><div><button id="config-discard" class="btn secondary" type="button" disabled>Discard edits</button><button id="config-save" class="btn primary" type="button" disabled>Save layer</button></div></div></section></div><div id="effective-config-modal" class="modal-backdrop" hidden><section class="modal effective-config-modal" role="dialog" aria-modal="true" aria-labelledby="effective-config-title" aria-describedby="effective-config-description"><button class="modal-close" type="button" aria-label="Close dialog" data-close-modal>×</button><div class="eyebrow">READ-ONLY PREVIEW</div><h2 id="effective-config-title">Effective configuration</h2><p id="effective-config-description">Shared defaults, base settings, and the environment override merged in order. Unsaved edits in the selected layer are included.</p><div id="config-preview-status" class="effective-config-status">Loading preview…</div><pre id="config-json-preview" class="effective-config-json"></pre><div class="modal-actions"><button class="btn secondary" type="button" data-close-modal>Close preview</button></div></section></div><div id="config-publish-modal" class="modal-backdrop" hidden><section class="modal" role="dialog" aria-modal="true" aria-labelledby="config-publish-title"><button class="modal-close" type="button" aria-label="Close dialog" data-close-modal>×</button><div class="modal-symbol publish-symbol">↑</div><h2 id="config-publish-title">Publish configuration?</h2><p>This publishes a complete configuration snapshot for every active service in this instance.</p><div class="modal-summary"><span>Selected service</span><strong id="config-publish-service">—</strong><span>Services affected</span><strong id="config-publish-impact">—</strong></div><div class="modal-actions"><button class="btn secondary" type="button" data-close-modal>Cancel</button><button class="btn primary" type="button" data-confirm-config-publish>Publish snapshot →</button></div></section></div>';

        const picker = document.getElementById("config-service");
        const editor = document.getElementById("config-json");
        const previewOutput = document.getElementById("config-json-preview");
        const previewStatus = document.getElementById("config-preview-status");
        const previewButton = document.getElementById("config-show-effective");
        const publishButton = document.getElementById("config-publish");
        const saveButton = document.getElementById("config-save");
        const discardButton = document.getElementById("config-discard");
        const layerList = document.getElementById("config-layer-list");
        const runtimeEnvironment = document.querySelector(".app-frame")?.dataset.runtimeEnvironment || "Current";
        let services = [], serviceLayers = [], assignedLayers = [], selectedLayer = null, loadedText = "{}", loadedEffectiveText = "{}", currentService = "", isDirty = false, hasPublishableDraft = false;
        const ensureReviewServiceLayers = serviceId => {
            const state = readReviewState();
            if (Array.isArray(state.serviceLayers[serviceId]) && state.serviceLayers[serviceId].length) return state;
            let base = {};
            if (serviceId === "TransactionProcessor" && !freshStartMode) base = {Processor:{QueueName:"transactions",MaxBatchSize:250},Features:{RetryEnabled:true}};
            for (const oldImport of state.imports.filter(item => item.serviceId === serviceId)) base = mergeObjects(base, JSON.parse(oldImport.jsonDocument || "{}"));
            if (state.configurations[serviceId]) base = mergeObjects(base, JSON.parse(state.configurations[serviceId]));
            state.serviceLayers[serviceId] = [
                {id:serviceId + "-base",name:"Base",scope:"service",serviceId,environmentName:"instance",enabled:true,jsonDocument:JSON.stringify(base,null,2)},
                {id:serviceId + "-environment",name:"Environment",scope:"service",serviceId,environmentName:"instance",enabled:true,jsonDocument:"{}"}
            ];
            writeReviewState(state);
            return state;
        };
        const effectiveConfiguration = () => {
            let result = {};
            for (const layer of [...assignedLayers].sort((left,right) => left.order - right.order)) {
                let document = layer.jsonDocument || "{}";
                if (selectedLayer && layer.id === selectedLayer.id) {
                    const edited = parseAppSettingsJson(editor.value);
                    if (!edited || typeof edited !== "object" || Array.isArray(edited)) throw new Error("The root value must be a JSON object.");
                    document = JSON.stringify(edited);
                }
                result = mergeObjects(result, JSON.parse(document));
            }
            return result;
        };
        const updatePreview = () => {
            try {
                const effective = effectiveConfiguration();
                previewOutput.textContent = JSON.stringify(effective, null, 2);
                previewStatus.textContent = (isDirty ? "Unsaved edits included · " : "Current draft · ") + "Shared defaults, base settings, and " + runtimeEnvironment + " overrides.";
                previewStatus.className = "preview-valid";
            } catch (error) {
                previewOutput.textContent = "";
                previewStatus.textContent = "Preview unavailable: " + error.message;
                previewStatus.className = "preview-invalid";
            }
        };
        const setStatus = (text, dirty = false) => {
            document.getElementById("config-save-status").innerHTML = (dirty ? '<i class="unsaved-dot"></i> ' : '<i class="green-dot"></i> ') + esc(text);
            isDirty = dirty;
            saveButton.disabled = !dirty || !selectedLayer;
            discardButton.disabled = !dirty;
            publishButton.disabled = dirty || !currentService || !hasPublishableDraft;
            previewButton.disabled = !currentService;
        };
        const showEmpty = () => {
            configurationPage.innerHTML = '<div class="page-heading"><div><div class="eyebrow">SERVICE CONFIGURATION</div><h1>No services configured yet</h1><p>Add a service to create its base and environment configuration layers.</p></div></div><section class="panel fresh-start-card"><div><div class="fresh-start-number">1</div><h2>Add a service</h2><p>Each service starts with appsettings.json and an environment override layer.</p><a class="btn primary" href="/Services">Open service catalog →</a></div></section>';
        };
        const renderConfiguration = async serviceId => {
            currentService = serviceId;
            try {
                let result, rawLayers;
                if (reviewMode) {
                    const state = ensureReviewServiceLayers(serviceId);
                    serviceLayers = state.serviceLayers[serviceId];
                    rawLayers = state.sharedLayers.filter(item => item.enabled).map((layer,index) => ({...layer,order:index}))
                        .concat(serviceLayers.map((layer,index) => ({...layer,order:state.sharedLayers.filter(item=>item.enabled).length+index})));
                    result = {publishedRevision:state.revisions[serviceId] || null,layers:rawLayers.map(layer=>({id:layer.id,name:layer.name,scope:layer.scope,order:layer.order}))};
                    const published = state.published[serviceId];
                    if (published) result.publishedRevision = published.revision;
                } else {
                    result = await api("/api/v1/admin/services/" + encodeURIComponent(serviceId) + "/configuration");
                    const allLayers = await api("/api/v1/admin/layers");
                    rawLayers = result.layers.map(summary => {
                        const layer = allLayers.find(item => item.id === summary.id);
                        return layer ? {...layer,order:summary.order} : {...summary,jsonDocument:"{}",enabled:true};
                    });
                    serviceLayers = rawLayers.filter(layer => layer.scope === "service");
                }
                assignedLayers = rawLayers;
                serviceLayers = serviceLayers.sort((left,right)=>left.order-right.order);
                document.getElementById("config-layer-count").textContent = serviceLayers.length + " service layers";
                document.getElementById("service-layer-count").textContent = String(serviceLayers.length);
                document.getElementById("config-environment").textContent = "Environment: " + runtimeEnvironment;
                selectedLayer = serviceLayers.find(layer => layer.id === selectedLayer?.id) || serviceLayers[0] || null;
                if (selectedLayer) {
                    layerList.innerHTML = serviceLayers.map((layer, index) => {
                        const base = layer.name === "Base";
                        const title = base ? "Base configuration" : runtimeEnvironment + " override";
                        const file = base ? "appsettings.json" : "appsettings." + runtimeEnvironment + ".json";
                        return '<div class="ordered-layer-row"><button class="shared-layer-item ' + (selectedLayer.id === layer.id ? "active" : "") + '" data-select-service-layer="' + esc(layer.id) + '"><span class="layer-status-dot enabled"></span><span><strong>' + esc(title) + '</strong><small>' + esc(file) + '</small></span><span class="layer-chevron">›</span></button><span class="layer-order-actions"><button type="button" data-move-service-layer="' + esc(layer.id) + '" data-direction="-1" aria-label="Move ' + esc(title) + ' earlier" ' + (index === 0 ? 'disabled' : '') + '>↑</button><button type="button" data-move-service-layer="' + esc(layer.id) + '" data-direction="1" aria-label="Move ' + esc(title) + ' later" ' + (index === serviceLayers.length - 1 ? 'disabled' : '') + '>↓</button></span></div>';
                    }).join("");
                    document.getElementById("config-layer-name").textContent = selectedLayer.name === "Base" ? "Base configuration" : runtimeEnvironment + " environment override";
                    document.getElementById("config-layer-summary").textContent = selectedLayer.name === "Base"
                        ? "Common settings for this service, loaded before the environment override."
                        : "Settings for " + runtimeEnvironment + " that override matching base and shared values.";
                    document.getElementById("config-layer-status").textContent = "Enabled";
                    document.getElementById("config-layer-status").className = "status-chip healthy";
                    editor.value = JSON.stringify(JSON.parse(selectedLayer.jsonDocument || "{}"), null, 2);
                    editor.disabled = false; saveButton.disabled = true; discardButton.disabled = true;
                } else {
                    layerList.innerHTML = '<p class="shared-empty">No service layers have been initialized.</p>';
                    editor.value = ""; editor.disabled = true;
                }
                loadedText = editor.value;
                updatePreview();
                loadedEffectiveText = JSON.stringify(effectiveConfiguration(), null, 2);
                hasPublishableDraft = serviceLayers.length > 0;
                document.getElementById("config-revision").textContent = result.publishedRevision ? "Published r" + result.publishedRevision : "Not published";
                document.getElementById("config-revision").className = "status-chip " + (result.publishedRevision ? "healthy" : "draft");
                document.getElementById("config-publish-service").textContent=serviceId;
                document.getElementById("config-publish-impact").textContent=services.filter(item=>item.enabled).length+" active services";
                document.getElementById("config-error").hidden = true;
                setStatus("Draft loaded");
            } catch (error) {
                document.getElementById("config-error").textContent = error.message;
                document.getElementById("config-error").hidden = false;
                setStatus("Could not load configuration");
            }
        };
        const loadConfiguration = async () => {
            try {
                services = reviewMode ? readReviewState().services : await api("/api/v1/admin/services");
                services = services.filter(item => item.enabled);
                if (!services.length) { showEmpty(); return; }
                picker.innerHTML = services.map(item => '<option value="' + esc(item.serviceId) + '">' + esc(item.displayName) + ' (' + esc(item.serviceId) + ')</option>').join("");
                    const previous = new URLSearchParams(location.search).get("service") || sessionStorage.getItem("configuration-selected-service");
                const selected = services.some(item => item.serviceId === previous) ? previous : services[0].serviceId;
                picker.value = selected;
                await renderConfiguration(selected);
            } catch (error) {
                document.getElementById("config-error").textContent = error.message;
                document.getElementById("config-error").hidden = false;
            }
        };
        picker.addEventListener("change", async () => {
            if (isDirty && !confirm("Discard unsaved edits and switch services?")) { picker.value = currentService; return; }
            sessionStorage.setItem("configuration-selected-service", picker.value);
            await renderConfiguration(picker.value);
        });
        layerList.addEventListener("click", event => {
            const move = event.target.closest("[data-move-service-layer]");
            if (move) {
                if (isDirty && !confirm("Discard unsaved edits before changing layer order?")) return;
                const from = serviceLayers.findIndex(layer => layer.id === move.dataset.moveServiceLayer);
                const to = from + Number(move.dataset.direction);
                if (from < 0 || to < 0 || to >= serviceLayers.length) return;
                const reordered = [...serviceLayers];
                [reordered[from], reordered[to]] = [reordered[to], reordered[from]];
                (async () => {
                    try {
                        if (reviewMode) {
                            const state = readReviewState();
                            state.serviceLayers[currentService] = reordered;
                            writeReviewState(state);
                        } else {
                            await api("/api/v1/admin/services/" + encodeURIComponent(currentService) + "/layers/order", {method:"PUT",body:JSON.stringify({layerIds:reordered.map(layer=>layer.id)})});
                        }
                        notify("Service layer order saved as a draft. Publish to apply it.");
                        await renderConfiguration(currentService);
                    } catch (error) { notify(error.message); }
                })();
                return;
            }
            const button = event.target.closest("[data-select-service-layer]");
            if (!button) return;
            if (isDirty && !confirm("Discard unsaved layer edits?")) return;
            selectedLayer = serviceLayers.find(layer => layer.id === button.dataset.selectServiceLayer) || null;
            if (selectedLayer) {
                editor.value = JSON.stringify(JSON.parse(selectedLayer.jsonDocument || "{}"), null, 2);
                loadedText = editor.value;
                renderConfiguration(currentService);
            }
        });
        editor.addEventListener("input", () => { setStatus("Unsaved changes", true); document.getElementById("config-error").hidden = true; updatePreview(); });
        previewButton.addEventListener("click", updatePreview);
        discardButton.addEventListener("click", () => { editor.value = loadedText; document.getElementById("config-error").hidden = true; updatePreview(); setStatus("Draft loaded"); });
        saveButton.addEventListener("click", async () => {
            let parsed;
            try { parsed = parseAppSettingsJson(editor.value); if (!parsed || typeof parsed !== "object" || Array.isArray(parsed)) throw new Error("The root value must be a JSON object."); }
            catch (error) { document.getElementById("config-error").textContent = "Invalid JSON: " + error.message; document.getElementById("config-error").hidden = false; return; }
            try {
                const normalized = JSON.stringify(parsed, null, 2);
                let saved;
                if (reviewMode) {
                    const state = readReviewState();
                    const stored = state.serviceLayers[currentService].find(layer => layer.id === selectedLayer.id);
                    stored.jsonDocument = normalized; selectedLayer.jsonDocument = normalized;
                    state.audit.unshift({actor:"Review user",action:"configuration.layer.saved",target:currentService+"/"+selectedLayer.name,createdAt:new Date().toISOString()});writeReviewState(state);
                } else saved=await api("/api/v1/admin/layers/" + selectedLayer.id, {method:"PUT",body:JSON.stringify({name:selectedLayer.name,jsonDocument:normalized,enabled:true,changeNote:"Edited " + selectedLayer.name + " service layer."})});
                if (saved) Object.assign(selectedLayer, saved);
                selectedLayer.jsonDocument = normalized;
                const assigned = assignedLayers.find(layer => layer.id === selectedLayer.id); if (assigned) assigned.jsonDocument = normalized;
                editor.value = normalized; loadedText = normalized; loadedEffectiveText = JSON.stringify(effectiveConfiguration(), null, 2); setStatus("Layer saved · not published");
                updatePreview();
                notify(reviewMode ? "Browser-only layer draft saved. It has not been published." : "Layer draft saved. Publish when you are ready to apply it.");
            } catch (error) { document.getElementById("config-error").textContent = error.message; document.getElementById("config-error").hidden = false; }
        });
        document.querySelector("[data-confirm-config-publish]").addEventListener("click", async event => {
            if (isDirty) { notify("Save the draft before publishing."); return; }
            try {
                let revision;
                if (reviewMode) {
                    const state = readReviewState();
                    const next = (state.revisions[currentService] || 0) + 1;
                    state.revisions[currentService] = next; state.published[currentService] = {revision:next,jsonDocument:loadedEffectiveText};
                    state.revisionHistory[currentService] ||= [];
                    state.revisionHistory[currentService].unshift({revision:next,actor:"Review user",changeNote:"Published from the service configuration editor.",publishedAt:new Date().toISOString(),jsonDocument:loadedEffectiveText});
                    state.audit.unshift({actor:"Review user",action:"configuration.published",target:currentService,createdAt:new Date().toISOString()});
                    writeReviewState(state); revision = next;
                } else {
                    const published = await api("/api/v1/admin/publish",{method:"POST",body:JSON.stringify({changeNote:"Published from the configuration editor."})});
                    revision = published.find(item => item.serviceId === currentService)?.revision;
                }
                if (!revision) { notify("There is no saved configuration to publish for this service."); return; }
                document.getElementById("config-revision").textContent = "Published r" + revision;
                document.getElementById("config-revision").className = "status-chip healthy";
                event.target.closest(".modal-backdrop").hidden=true;
                setStatus("Published r" + revision);
                notify(reviewMode ? "Sample configuration published in this browser." : "Configuration published as revision " + revision + ".");
            } catch (error) { notify(error.message); }
        });
        loadConfiguration();
    }

    const overviewRoot = document.querySelector(".content");
    if (overviewRoot?.querySelector(".stats-grid")) {
        overviewRoot.innerHTML = '<div class="page-heading"><div><div class="eyebrow">CONFIGURATION INSTANCE</div><h1>Overview</h1><p id="overview-summary">Loading your services and recent changes…</p></div><a class="btn primary" href="/Services">Manage services →</a></div><div class="stats-grid"><article class="stat-card"><div class="stat-label">Active services</div><div class="stat-value" id="overview-services">—</div><div class="stat-meta">Registered in this instance</div></article><article class="stat-card"><div class="stat-label">Active API keys</div><div class="stat-value" id="overview-keys">—</div><div class="stat-meta">Scoped to active services</div></article><article class="stat-card"><div class="stat-label">Latest published revision</div><div class="stat-value" id="overview-revision">—</div><div class="stat-meta" id="overview-revision-service">No published configuration</div></article></div><div class="overview-grid"><section class="panel activity-panel"><div class="panel-heading"><div><h2>Recent activity</h2><p>Latest recorded operator changes</p></div><a class="text-action" href="/Audit">View audit log →</a></div><div id="overview-activity" class="activity-list"></div></section><section class="panel environment-panel"><div class="panel-heading"><div><h2>Services</h2><p>Configuration status by service</p></div><a class="text-action" href="/Services">Service catalog →</a></div><div id="overview-service-list" class="environment-list"></div></section></div>';
        const loadOverview = async () => {
            try {
                let services, audit, revisions = [], keyCount = 0;
                if (reviewMode) {
                    const state = readReviewState(); services = state.services.filter(item=>item.enabled); audit = state.audit;
                    keyCount = state.keys.filter(item=>!item.revokedAt).length;
                    revisions = Object.entries(state.revisionHistory).flatMap(([serviceId,items])=>(items||[]).map(item=>({...item,serviceId})));
                } else {
                    services = (await api("/api/v1/admin/services")).filter(item=>item.enabled);
                    audit = await api("/api/v1/admin/audit");
                    const groups=await Promise.all(services.map(async service=>{
                        const [keys,items]=await Promise.all([api("/api/v1/admin/services/"+encodeURIComponent(service.serviceId)+"/api-keys"),api("/api/v1/admin/services/"+encodeURIComponent(service.serviceId)+"/revisions")]);
                        return {keys,items:items.map(item=>({...item,serviceId:service.serviceId}))};
                    }));
                    keyCount=groups.flatMap(group=>group.keys).filter(key=>!key.revokedAt).length;
                    revisions=groups.flatMap(group=>group.items);
                }
                revisions.sort((a,b)=>new Date(b.publishedAt)-new Date(a.publishedAt));
                const latest=revisions[0];
                document.getElementById("overview-summary").textContent=services.length?`${services.length} active ${services.length===1?"service":"services"} in this configuration-service instance.`:"No services yet. Add one to start managing configuration.";
                document.getElementById("overview-services").textContent=services.length;
                document.getElementById("overview-keys").textContent=keyCount;
                document.getElementById("overview-revision").textContent=latest?"r"+latest.revision:"—";
                document.getElementById("overview-revision-service").textContent=latest?latest.serviceId:"No published configuration";
                document.getElementById("overview-activity").innerHTML=audit.length?audit.slice(0,5).map(item=>'<div class="activity-row"><div class="activity-symbol blue-bg">•</div><div class="activity-copy"><strong>'+esc(item.action.replace(/[._]/g," "))+'</strong><span>'+esc(item.target)+' · '+esc(item.actor)+'</span></div><time>'+new Date(item.createdAt).toLocaleString()+'</time></div>').join(""):'<div class="empty-state"><strong>No activity yet</strong><p>Configuration changes and publishes will appear here.</p></div>';
                document.getElementById("overview-service-list").innerHTML=services.length?services.slice(0,6).map(service=>'<div class="environment-row"><span class="env-indicator"></span><div class="env-copy"><strong>'+esc(service.displayName)+'</strong><small>'+esc(service.serviceId)+'</small></div><a class="row-link" href="/Configuration?service='+encodeURIComponent(service.serviceId)+'">Open →</a></div>').join(""):'<div class="empty-state"><strong>No services yet</strong><p><a href="/Services">Add your first service →</a></p></div>';
            }catch(error){document.getElementById("overview-summary").textContent=error.message;}
        };
        loadOverview();
    }

    const sharedRoot = document.getElementById("shared-layer-list");
    if (sharedRoot) {
        let layers = [], services = [], selected = null, orderChanged = false;
        const json = document.getElementById("shared-json");
        const render = () => {
            const query = document.getElementById("shared-layer-filter").value.toLowerCase();
            const visible = layers.filter(layer => layer.name.toLowerCase().includes(query));
            const filtering = query.length > 0;
            document.getElementById("shared-layer-count").textContent = String(layers.length);
            sharedRoot.innerHTML = visible.length ? visible.map(layer => {
                const index = layers.findIndex(item => item.id === layer.id);
                return '<div class="ordered-layer-row"><button class="shared-layer-item ' + (selected?.id === layer.id ? "active" : "") + '" data-select-shared-layer="' + esc(layer.id) + '"><span class="layer-status-dot ' + (layer.enabled ? "enabled" : "") + '"></span><span><strong>' + esc(layer.name) + '</strong><small>' + (layer.enabled ? "Active draft" : "Removed") + '</small></span><span class="layer-chevron">›</span></button><span class="layer-order-actions"><button type="button" data-move-shared-layer="' + esc(layer.id) + '" data-direction="-1" aria-label="Move ' + esc(layer.name) + ' earlier" ' + (filtering || index === 0 ? 'disabled' : '') + '>↑</button><button type="button" data-move-shared-layer="' + esc(layer.id) + '" data-direction="1" aria-label="Move ' + esc(layer.name) + ' later" ' + (filtering || index === layers.length - 1 ? 'disabled' : '') + '>↓</button></span></div>';
            }).join("") : '<p class="shared-empty">No shared layers yet. Add one to define defaults for services.</p>';
            const orderButton = document.getElementById("apply-shared-order");
            if (orderButton) orderButton.disabled = !orderChanged;
            document.getElementById("shared-service-count").textContent = services.filter(x => x.enabled).length + " services";
            document.getElementById("publish-impact").textContent = services.filter(x => x.enabled).length + " active services";
            if (!selected) {
                document.getElementById("shared-layer-name").textContent = "Select a shared layer";
                document.getElementById("shared-layer-summary").textContent = "Shared defaults are applied before service-specific settings.";
                json.value = ""; json.disabled = true;
                document.getElementById("shared-save").disabled = true;
                document.getElementById("shared-disable").disabled = true;
                document.getElementById("shared-layer-status").textContent = "—";
                return;
            }
            document.getElementById("shared-layer-name").textContent = selected.name;
            document.getElementById("shared-layer-summary").textContent = services.filter(x => x.enabled).length + " active services inherit shared layers before their service-specific settings.";
            document.getElementById("shared-layer-status").textContent = selected.enabled ? "Enabled" : "Removed";
            document.getElementById("shared-layer-status").className = "status-chip " + (selected.enabled ? "healthy" : "revoked");
            json.disabled = false;
            if (json.dataset.layerId !== selected.id) json.value = JSON.stringify(JSON.parse(selected.jsonDocument || "{}"), null, 2);
            json.dataset.layerId = selected.id;
            document.getElementById("shared-save").disabled = false;
            document.getElementById("shared-disable").disabled = false;
            document.getElementById("shared-disable").textContent = selected.enabled ? "Remove layer" : "Re-enable layer";
        };
        const load = async () => {
            try {
                const result = await Promise.all([api("/api/v1/admin/layers"), api("/api/v1/admin/services")]);
                layers = result[0].filter(item => item.scope === "shared").sort((a,b)=>(a.sortOrder??0)-(b.sortOrder??0)||a.name.localeCompare(b.name));
                services = result[1];
            } catch (error) {
                if (!reviewMode) { notify(error.message); return; }
                const state = readReviewState();
                services = state.services;
                layers = state.sharedLayers;
            }
            selected = selected || layers[0] || null;
            render();
        };
        document.getElementById("shared-layer-filter").addEventListener("input", render);
        sharedRoot.addEventListener("click", event => {
            const move = event.target.closest("[data-move-shared-layer]");
            if (!move) return;
            const from = layers.findIndex(layer => layer.id === move.dataset.moveSharedLayer);
            const to = from + Number(move.dataset.direction);
            if (from < 0 || to < 0 || to >= layers.length) return;
            [layers[from], layers[to]] = [layers[to], layers[from]];
            orderChanged = true;
            render();
        });
        document.getElementById("apply-shared-order")?.addEventListener("click", async event => {
            const button = event.currentTarget;
            button.disabled = true;
            try {
                if (reviewMode) {
                    const state = readReviewState();
                    state.sharedLayers = layers;
                    writeReviewState(state);
                } else {
                    await api("/api/v1/admin/shared-layers/order", {method:"PUT",body:JSON.stringify({layerIds:layers.map(layer=>layer.id)})});
                }
                orderChanged = false;
                render();
                document.getElementById("shared-save-state").innerHTML = '<i class="green-dot"></i> Order saved · not published';
                notify("Shared order applied to every service as a draft. Publish to apply it.");
            } catch (error) { button.disabled = false; notify(error.message); }
        });
        json.addEventListener("input", () => document.getElementById("shared-save-state").innerHTML = '<i class="unsaved-dot"></i> Unsaved changes');
        sharedRoot.addEventListener("click", event => {
            const button = event.target.closest("[data-select-shared-layer]");
            if (!button) return;
            selected = layers.find(item => item.id === button.dataset.selectSharedLayer) || null;
            render();
        });
        document.querySelector("[data-shared-add-layer]")?.addEventListener("click", () => {
            if (reviewMode && !freshStartMode) { notify("Shared-layer editing is sample-only in this review mode."); return; }
            document.getElementById("shared-new-modal").hidden = false;
        });
        document.querySelector("[data-create-shared-layer]")?.addEventListener("click", async () => {
            const name = document.getElementById("new-shared-name").value.trim();
            if (!name) { notify("Enter a name for the shared layer."); return; }
            if (reviewMode && freshStartMode) {
                const state = readReviewState();
                const layer = {id:"fresh-" + crypto.randomUUID(),name,scope:"shared",enabled:true,jsonDocument:"{}"};
                state.sharedLayers.push(layer); writeReviewState(state);
                document.getElementById("shared-new-modal").hidden = true;
                document.getElementById("new-shared-name").value = "";
                layers = state.sharedLayers; selected = layer; render();
                notify("Sample shared layer created in this browser.");
                return;
            }
            try {
                const layer = await api("/api/v1/admin/layers", {method:"POST",body:JSON.stringify({name,scope:"shared",serviceId:null,environmentName:null,jsonDocument:"{}",changeNote:"Created in shared configuration UI."})});
                document.getElementById("shared-new-modal").hidden = true;
                document.getElementById("new-shared-name").value = "";
                await load();
                selected = layers.find(item => item.id === layer.id) || selected;
                render();
                notify("Shared layer created and assigned to active services as a draft.");
            } catch (error) { notify(error.message); }
        });
        document.getElementById("shared-save")?.addEventListener("click", async () => {
            if (!selected) return;
            let parsed;
            try { parsed = parseAppSettingsJson(json.value); if (!parsed || Array.isArray(parsed) || typeof parsed !== "object") throw new Error("The root value must be a JSON object."); }
            catch (error) { notify("Configuration JSON: " + error.message); return; }
            if (reviewMode && freshStartMode) {
                selected.jsonDocument = JSON.stringify(parsed);
                const state = readReviewState();
                const savedLayer = state.sharedLayers.find(item => item.id === selected.id);
                if (savedLayer) savedLayer.jsonDocument = selected.jsonDocument;
                writeReviewState(state);
                document.getElementById("shared-save-state").innerHTML = '<i class="green-dot"></i> Draft saved · not published';
                notify("Sample shared draft saved in this browser.");
                return;
            }
            if (reviewMode) { notify("Draft changes are sample-only in review mode."); return; }
            try {
                const updated = await api("/api/v1/admin/layers/" + selected.id, {method:"PUT",body:JSON.stringify({name:selected.name,jsonDocument:JSON.stringify(parsed),enabled:selected.enabled,changeNote:"Edited in shared configuration UI."})});
                Object.assign(selected,updated); selected.jsonDocument = JSON.stringify(parsed); json.dataset.layerId = selected.id;
                document.getElementById("shared-save-state").innerHTML = '<i class="green-dot"></i> Draft saved · not published';
                notify("Shared draft saved. Publish when ready to apply it.");
            } catch (error) { notify(error.message); }
        });
        document.getElementById("shared-disable")?.addEventListener("click", async () => {
            if (!selected) return;
            const enabled = !selected.enabled;
            if (reviewMode && freshStartMode) {
                selected.enabled = enabled;
                const state = readReviewState();
                const savedLayer = state.sharedLayers.find(item => item.id === selected.id);
                if (savedLayer) savedLayer.enabled = enabled;
                writeReviewState(state); render(); notify("Sample layer status changed in this browser."); return;
            }
            if (reviewMode) { selected.enabled = enabled; render(); notify("Sample layer status changed in review mode."); return; }
            try {
                const updated = await api("/api/v1/admin/layers/" + selected.id, {method:"PUT",body:JSON.stringify({name:selected.name,jsonDocument:selected.jsonDocument,enabled,changeNote:enabled?"Shared layer restored.":"Shared layer logically removed."})});
                Object.assign(selected,updated); render();
                document.getElementById("shared-save-state").innerHTML = '<i class="unsaved-dot"></i> Publish to apply';
                notify(enabled ? "Layer re-enabled as a draft." : "Layer removed logically; history is retained.");
            } catch (error) { notify(error.message); }
        });
        document.querySelector("[data-publish-shared]")?.addEventListener("click", async () => {
            if (reviewMode) { document.getElementById("publish-modal").hidden = true; notify("Publish is sample-only in review mode."); return; }
            try {
                await api("/api/v1/admin/publish",{method:"POST",body:JSON.stringify({changeNote:"Published shared configuration changes."})});
                document.getElementById("publish-modal").hidden = true;
                document.getElementById("shared-save-state").innerHTML = '<i class="green-dot"></i> Published';
                notify("Published snapshots for active services.");
            } catch (error) { notify(error.message); }
        });
        load();
    }

    const serviceRows = document.getElementById("services-rows");
    if (serviceRows) {
        let services = [];
        const render = () => {
            const filter = document.getElementById("service-state-filter").value;
            const visible = services.filter(item => filter === "all" || (filter === "active" ? item.enabled : !item.enabled));
            document.getElementById("service-count").textContent = visible.length + " shown · " + services.filter(item => item.enabled).length + " active";
            serviceRows.innerHTML = visible.length ? visible.map(item => '<tr><td><a class="row-link" href="/Configuration?service=' + encodeURIComponent(item.serviceId) + '"><code>' + esc(item.serviceId) + '</code></a></td><td>' + esc(item.displayName) + '</td><td>' + (item.createdAt ? new Date(item.createdAt).toLocaleDateString() : "—") + '</td><td><span class="status-chip ' + (item.enabled ? "healthy" : "revoked") + '">' + (item.enabled ? "Active" : "Removed") + '</span></td><td>' + (item.enabled ? '<button class="row-link" data-remove-service="' + esc(item.serviceId) + '">Remove</button>' : '<button class="row-link" data-restore-service="' + esc(item.serviceId) + '">Restore</button>') + '</td></tr>').join("") : '<tr><td colspan="5" class="table-empty">' + (services.length ? "No services match this filter." : "No services yet. Add one to start configuring layers.") + '</td></tr>';
        };
        const load = async () => {
            try { services = await api("/api/v1/admin/services"); }
            catch (error) {
                if (!reviewMode) { notify(error.message); return; }
                services = readReviewState().services;
            }
            render();
        };
        document.getElementById("service-state-filter").addEventListener("change", render);
        document.querySelector("[data-create-service]")?.addEventListener("click", async () => {
            const serviceId = document.getElementById("new-service-id").value.trim();
            const displayName = document.getElementById("new-service-name").value.trim();
            if (!serviceId || !displayName) { notify("Enter both a service ID and display name."); return; }
            if (reviewMode) {
                const state = readReviewState();
                if (state.services.some(item => item.serviceId.toLowerCase() === serviceId.toLowerCase())) { notify("A service with this ID already exists."); return; }
                state.services.push({serviceId,displayName,enabled:true,createdAt:new Date().toISOString()});
                state.audit.unshift({actor:"Review user",action:"service.created",target:serviceId,createdAt:new Date().toISOString()});
                writeReviewState(state);
                document.getElementById("add-service-modal").hidden = true;
                document.getElementById("new-service-id").value = "";
                document.getElementById("new-service-name").value = "";
                await load();
                notify("Sample service added. It is stored only in this browser.");
                return;
            }
            try {
                await api("/api/v1/admin/services",{method:"POST",body:JSON.stringify({serviceId,displayName})});
                document.getElementById("add-service-modal").hidden = true;
                await load();
                notify("Service added with base and environment layers.");
            } catch(error) { notify(error.message); }
        });
        serviceRows.addEventListener("click", async event => {
            const remove = event.target.closest("[data-remove-service]");
            const restore = event.target.closest("[data-restore-service]");
            const id = remove?.dataset.removeService || restore?.dataset.restoreService;
            if (!id) return;
            if (reviewMode) {
                const state = readReviewState();
                const service = state.services.find(item => item.serviceId === id);
                if (service) service.enabled = Boolean(restore);
                writeReviewState(state);
                await load();
                notify(restore ? id + " restored in this browser." : id + " removed in this browser.");
                return;
            }
            if (remove && !confirm("Remove " + id + "? Runtime access stops; settings and history are retained.")) return;
            try {
                await api("/api/v1/admin/services/" + encodeURIComponent(id) + (restore ? "/restore" : ""),{method:restore?"POST":"DELETE"});
                await load();
                notify(restore ? id + " restored." : id + " removed logically.");
            } catch(error) { notify(error.message); }
        });
        load();
    }

    const auditPage = document.querySelector(".audit-page");
    if(auditPage){
        const rows=document.getElementById("audit-rows");let entries=[],visibleEntries=[];
        const actionLabel=value=>String(value||"").replace(/[._]/g," ").replace(/\b\w/g,char=>char.toUpperCase());
        const render=()=>{
            const action=document.getElementById("audit-action-filter").value,actor=document.getElementById("audit-actor-filter").value,query=document.getElementById("audit-search").value.trim().toLowerCase();
            const visible=entries.filter(item=>(!action||item.action===action)&&(!actor||item.actor===actor)&&(!query||String(item.target).toLowerCase().includes(query)));
            visibleEntries=visible;
            document.getElementById("audit-result-count").textContent=`${visible.length} of ${entries.length} entries`;
            rows.innerHTML=visible.length?visible.map(item=>'<tr><td><span class="audit-action edit-action">'+esc(actionLabel(item.action))+'</span></td><td>'+esc(item.actor)+'</td><td>'+esc(item.target)+(item.changeNote?'<small class="audit-note">'+esc(item.changeNote)+'</small>':'')+'</td><td>'+new Date(item.createdAt).toLocaleString()+'</td></tr>').join(""):'<tr><td colspan="4" class="table-empty">'+(entries.length?"No audit entries match these filters.":"No operator activity has been recorded yet.")+'</td></tr>';
        };
        const load=async()=>{
            try{
                entries=reviewMode?readReviewState().audit:await api("/api/v1/admin/audit");
                const actions=[...new Set(entries.map(item=>item.action))].sort(),actors=[...new Set(entries.map(item=>item.actor))].sort();
                document.getElementById("audit-action-filter").innerHTML='<option value="">All actions</option>'+actions.map(item=>'<option value="'+esc(item)+'">'+esc(actionLabel(item))+'</option>').join("");
                document.getElementById("audit-actor-filter").innerHTML='<option value="">All operators</option>'+actors.map(item=>'<option value="'+esc(item)+'">'+esc(item)+'</option>').join("");
                render();
            }catch(error){rows.innerHTML='<tr><td colspan="4" class="table-empty">'+esc(error.message)+'</td></tr>';}
        };
        ["audit-action-filter","audit-actor-filter"].forEach(id=>document.getElementById(id).addEventListener("change",render));
        document.getElementById("audit-search").addEventListener("input",render);
        document.getElementById("clear-audit-filters").addEventListener("click",()=>{document.getElementById("audit-action-filter").value="";document.getElementById("audit-actor-filter").value="";document.getElementById("audit-search").value="";render();});
        document.getElementById("export-audit").addEventListener("click",()=>{
            const quote=value=>'"'+String(value??"").replace(/"/g,'""')+'"';
            const csv=[['Action','Operator','Target','Change note','Date and time'],...visibleEntries.map(item=>[item.action,item.actor,item.target,item.changeNote,new Date(item.createdAt).toISOString()])].map(row=>row.map(quote).join(",")).join("\r\n");
            const url=URL.createObjectURL(new Blob([csv],{type:"text/csv;charset=utf-8"})),link=document.createElement("a");link.href=url;link.download="configuration-audit.csv";link.click();URL.revokeObjectURL(url);
        });
        load();
    }

    const revisionsPage = document.querySelector(".revisions-page");
    if (revisionsPage) {
        const servicePicker=document.getElementById("revision-service"), list=document.getElementById("revision-list");
        let services=[], revisions=[];
        const flatten=(value,prefix="",result=Object.create(null))=>{
            for(const [key,item] of Object.entries(value||{})){
                const path=prefix?prefix+":"+key:key;
                if(item&&typeof item==="object"&&!Array.isArray(item))flatten(item,path,result);else result[path]=Array.isArray(item)?JSON.stringify(item):String(item);
            }
            return result;
        };
        const fillCompareOptions=()=>{
            const options=revisions.map(item=>'<option value="'+item.revision+'">r'+item.revision+' · '+new Date(item.publishedAt).toLocaleString()+'</option>').join("");
            document.getElementById("compare-from").innerHTML=options;
            document.getElementById("compare-to").innerHTML=options;
            const from=document.getElementById("compare-from"),to=document.getElementById("compare-to");
            if(revisions.length>1){from.value=revisions[1].revision;to.value=revisions[0].revision;}
            document.getElementById("compare-revisions").disabled=revisions.length<2;
        };
        const render=()=>{
            document.getElementById("revision-count").textContent=revisions.length?`${revisions.length} published ${revisions.length===1?"snapshot":"snapshots"}`:"No published snapshots";
            document.getElementById("current-revision").textContent=revisions.length?"Current: r"+revisions[0].revision:"Not published";
            document.getElementById("current-revision").className="status-chip "+(revisions.length?"healthy":"archived");
            list.innerHTML=revisions.length?revisions.map((item,index)=>'<article class="revision-row '+(index===0?"current":"")+'"><div class="timeline-marker"><i></i></div><div class="revision-card"><div class="revision-top"><div><span class="revision-number">r'+item.revision+'</span><span class="status-chip '+(index===0?"healthy":"archived")+'">'+(index===0?"Current":"Published")+'</span></div><time>'+new Date(item.publishedAt).toLocaleString()+'</time></div><h3>'+esc(item.changeNote||"Configuration snapshot")+'</h3><p>Published by '+esc(item.actor||"Unknown operator")+' · '+esc(servicePicker.value)+'</p><div class="revision-meta"><button class="row-link" data-restore-revision="'+item.revision+'" '+(index===0?'disabled':'')+'>Restore snapshot →</button></div></div></article>').join(""):'<div class="empty-state"><strong>No published snapshots yet</strong><p>Save a configuration draft and publish it to create the first revision.</p><a href="/Configuration?service='+encodeURIComponent(servicePicker.value)+'">Open configuration →</a></div>';
            fillCompareOptions();
        };
        const load=async()=>{
            try{
                services=(reviewMode?readReviewState().services:await api("/api/v1/admin/services")).filter(item=>item.enabled);
                if(!services.length){servicePicker.innerHTML='<option value="">No services yet</option>';servicePicker.disabled=true;revisions=[];render();return;}
                servicePicker.disabled=false;servicePicker.innerHTML=services.map(item=>'<option value="'+esc(item.serviceId)+'">'+esc(item.displayName)+' ('+esc(item.serviceId)+')</option>').join("");
                const requested=new URLSearchParams(location.search).get("service");if(services.some(item=>item.serviceId===requested))servicePicker.value=requested;
                await loadRevisions();
            }catch(error){list.innerHTML='<div class="empty-state"><strong>Could not load revision history</strong><p>'+esc(error.message)+'</p></div>';}
        };
        const loadRevisions=async()=>{
            if(reviewMode)revisions=readReviewState().revisionHistory[servicePicker.value]||[];
            else revisions=await api("/api/v1/admin/services/"+encodeURIComponent(servicePicker.value)+"/revisions");
            revisions=[...revisions].sort((a,b)=>b.revision-a.revision);render();
        };
        servicePicker.addEventListener("change",loadRevisions);
        document.getElementById("compare-revisions").addEventListener("click",()=>{document.getElementById("revision-diff").hidden=true;document.getElementById("revision-compare-modal").hidden=false;});
        document.getElementById("run-revision-compare").addEventListener("click",async()=>{
            const from=Number(document.getElementById("compare-from").value),to=Number(document.getElementById("compare-to").value),output=document.getElementById("revision-diff");
            if(from===to){output.textContent="Choose two different revisions.";output.hidden=false;return;}
            try{
                const getJson=async revision=>{
                    if(reviewMode)return JSON.parse(revisions.find(item=>item.revision===revision).jsonDocument||"{}");
                    const value=await api("/api/v1/admin/services/"+encodeURIComponent(servicePicker.value)+"/revisions/"+revision+"/configuration");
                    return typeof value==="string"?JSON.parse(value):value;
                };
                const before=flatten(await getJson(from)),after=flatten(await getJson(to));
                const changes=[...new Set([...Object.keys(before),...Object.keys(after)])].filter(key=>before[key]!==after[key]).sort();
                output.innerHTML=changes.length?'<div class="diff-header"><span>Setting</span><span>r'+from+'</span><span>r'+to+'</span></div>'+changes.map(key=>'<div class="diff-row"><code>'+esc(key)+'</code><code>'+esc(before[key]??"(not set)")+'</code><code>'+esc(after[key]??"(not set)")+'</code></div>').join(""):'<p>No configuration values changed between these revisions.</p>';
                output.hidden=false;
            }catch(error){output.textContent=error.message;output.hidden=false;}
        });
        list.addEventListener("click",async event=>{
            const button=event.target.closest("[data-restore-revision]");if(!button)return;
            const revision=Number(button.dataset.restoreRevision);
            if(!confirm(`Restore r${revision}? This immediately publishes it as a new revision.`))return;
            try{
                if(reviewMode){const state=readReviewState(),history=state.revisionHistory[servicePicker.value]||[],source=history.find(item=>item.revision===revision);if(!source)return;const next=(history[0]?.revision||0)+1;const restored={...source,revision:next,actor:"Review user",changeNote:`Restored from r${revision}`,publishedAt:new Date().toISOString()};history.unshift(restored);state.revisionHistory[servicePicker.value]=history;state.revisions[servicePicker.value]=next;state.published[servicePicker.value]={revision:next,jsonDocument:source.jsonDocument};state.audit.unshift({actor:"Review user",action:"configuration.restored",target:servicePicker.value+"/r"+revision,createdAt:restored.publishedAt});writeReviewState(state);}
                else await api("/api/v1/admin/services/"+encodeURIComponent(servicePicker.value)+"/revisions/"+revision+"/restore",{method:"POST",body:JSON.stringify({changeNote:`Restored from r${revision} in revision history.`})});
                await loadRevisions();notify(`Revision r${revision} restored as a new published snapshot.`);
            }catch(error){notify(error.message);}
        });
        load();
    }

    const apiKeyPage = document.querySelector(".api-keys-page");
    if (apiKeyPage) {
        const rows = document.getElementById("api-key-rows");
        const serviceFilter = document.getElementById("api-key-service-filter");
        const statusFilter = document.getElementById("api-key-state-filter");
        const servicePicker = document.getElementById("new-key-service");
        const render = keys => {
            const serviceId = serviceFilter.value;
            const status = statusFilter.value;
            const visible = keys.filter(item => (!serviceId || item.serviceId === serviceId) && (status === "all" || (status === "active" ? !item.revokedAt : Boolean(item.revokedAt))));
            document.getElementById("api-key-count").textContent = `${visible.length} shown · ${keys.filter(item => !item.revokedAt).length} active`;
            rows.innerHTML = visible.length ? visible.map(item => '<tr><td><strong>' + esc(item.serviceId) + '</strong></td><td>' + esc(item.name) + '</td><td>' + new Date(item.createdAt).toLocaleString() + '</td><td><span class="status-chip ' + (item.revokedAt ? "revoked" : "healthy") + '">' + (item.revokedAt ? "Revoked" : "Active") + '</span></td><td>' + (item.revokedAt ? '—' : '<button class="row-link" data-revoke-key="' + esc(item.id) + '">Revoke</button>') + '</td></tr>').join("") : '<tr><td colspan="5" class="table-empty">' + (keys.length ? "No keys match these filters." : "No API keys have been issued yet. Create a key for a service when it is ready to connect.") + '</td></tr>';
        };
        let keys = [];
        const load = async () => {
            try {
                const services = reviewMode ? readReviewState().services : await api("/api/v1/admin/services");
                const activeServices = services.filter(item => item.enabled);
                servicePicker.innerHTML = activeServices.length ? activeServices.map(item => '<option value="' + esc(item.serviceId) + '">' + esc(item.displayName) + ' (' + esc(item.serviceId) + ')</option>').join("") : '<option value="">Add a service first</option>';
                servicePicker.disabled = activeServices.length === 0;
                document.getElementById("create-api-key").disabled = activeServices.length === 0;
                const current = serviceFilter.value;
                serviceFilter.innerHTML = '<option value="">All services</option>' + services.map(item => '<option value="' + esc(item.serviceId) + '">' + esc(item.displayName) + '</option>').join("");
                serviceFilter.value = current;
                if (reviewMode) keys = readReviewState().keys;
                else keys = (await Promise.all(services.map(async item => (await api("/api/v1/admin/services/" + encodeURIComponent(item.serviceId) + "/api-keys")).map(key=>({...key,serviceId:item.serviceId}))))).flat();
                render(keys);
            } catch (error) { rows.innerHTML = '<tr><td colspan="5" class="table-empty">' + esc(error.message) + '</td></tr>'; }
        };
        serviceFilter.addEventListener("change",()=>render(keys));
        statusFilter.addEventListener("change",()=>render(keys));
        document.getElementById("create-api-key").addEventListener("click",async()=>{
            const serviceId=servicePicker.value, name=document.getElementById("new-key-name").value.trim(), error=document.getElementById("key-create-error");
            if(!serviceId||!name){error.textContent="Choose a service and enter a key name.";error.hidden=false;return;}
            try{
                let secret;
                if(reviewMode){
                    const state=readReviewState(), bytes=crypto.getRandomValues(new Uint8Array(8));
                    secret="review-only-"+Array.from(bytes,byte=>byte.toString(16).padStart(2,"0")).join("");
                    const createdAt=new Date().toISOString();state.keys.push({id:crypto.randomUUID(),serviceId,name,createdAt,revokedAt:null});state.audit.unshift({actor:"Review user",action:"api-key.created",target:serviceId+"/"+name,createdAt});writeReviewState(state);
                }else{
                    const result=await api("/api/v1/admin/services/"+encodeURIComponent(serviceId)+"/api-keys",{method:"POST",body:JSON.stringify({name})});
                    secret=result.apiKey;
                }
                document.getElementById("key-modal").hidden=true;
                document.getElementById("new-key-name").value="";
                document.getElementById("one-time-key-value").textContent=secret;
                document.getElementById("key-reveal-modal").hidden=false;
                await load();
            }catch(ex){error.textContent=ex.message;error.hidden=false;}
        });
        rows.addEventListener("click",async event=>{
            const button=event.target.closest("[data-revoke-key]");if(!button)return;
            const key=keys.find(item=>item.id===button.dataset.revokeKey);if(!key||!confirm("Revoke this key? Any application using it will lose access immediately."))return;
            try{
                if(reviewMode){const state=readReviewState(),record=state.keys.find(item=>item.id===key.id);if(record){record.revokedAt=new Date().toISOString();state.audit.unshift({actor:"Review user",action:"api-key.revoked",target:record.serviceId+"/"+record.name,createdAt:record.revokedAt});}writeReviewState(state);}
                else await api("/api/v1/admin/api-keys/"+encodeURIComponent(key.id),{method:"DELETE"});
                await load();notify("API key revoked.");
            }catch(error){notify(error.message);}
        });
        document.getElementById("copy-api-key").addEventListener("click",async()=>{
            const value=document.getElementById("one-time-key-value").textContent;
            try{await navigator.clipboard.writeText(value);notify("Key copied. Store it in your deployment secret store.");}
            catch{notify("Clipboard access is unavailable. Select and copy the key manually.");}
        });
        document.querySelectorAll("#key-reveal-modal [data-close-modal]").forEach(button=>button.addEventListener("click",()=>{document.getElementById("one-time-key-value").textContent="";}));
        serviceFilter.addEventListener("change",()=>{servicePicker.value=serviceFilter.value||servicePicker.value;});
        load();
    }

})();
