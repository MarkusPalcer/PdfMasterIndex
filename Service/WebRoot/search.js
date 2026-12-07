$(() => {
    const $searchInput = $('#search-input');
    const $searchIcon = $('.search-icon');
    const $searchError = $('#search-error');
    const $searchSpinner = $('#search-spinner');
    const $searchResultsContainer = $('#search-results-container');
    const $filterIcon = $('#filter-icon');
    const $filterPopup = $('#filter-popup');
    const $scanPathsList = $('#scanpaths-list');
    const $tagFilterIcon = $('#tag-filter-icon');
    const $tagFilterPopup = $('#tag-filter-popup');
    const $tagsList = $('#tags-list');

    let allScanPaths = [];
    let activeScanPathIds = new Set();
    let allTags = [];
    let activeTagIds = new Set();
    let tagHandling = 'Or';

    let scanPathsLoaded = false;
    let tagsLoaded = false;

    function updateUrl() {
        const params = new URLSearchParams();
        const query = $searchInput.val();
        if (query) params.set('q', query);

        if (allScanPaths.length > 0) {
            if (activeScanPathIds.size === 0) {
                params.set('sp', 'none');
            } else if (activeScanPathIds.size < allScanPaths.length) {
                params.set('sp', Array.from(activeScanPathIds).join(','));
            }
        }

        if (activeTagIds.size > 0) {
            params.set('t', Array.from(activeTagIds).join(','));
        }

        if (tagHandling !== 'Or') {
            params.set('th', tagHandling);
        }

        const url = new URL(window.location);
        url.search = params.toString();
        history.replaceState(null, '', url);
    }

    function checkInitialSearch() {
        if (scanPathsLoaded && tagsLoaded) {
            const params = new URLSearchParams(window.location.search);
            const query = params.get('q');
            if (query) {
                onSearchTriggered();
            }
        }
    }

    async function fetchScanPaths() {
        try {
            allScanPaths = await $.getJSON('/api/v1/scanpaths');
            const params = new URLSearchParams(window.location.search);
            const spParam = params.get('sp');
            if (spParam === 'none') {
                activeScanPathIds = new Set();
            } else if (spParam) {
                const ids = spParam.split(',').map(Number);
                activeScanPathIds = new Set(ids.filter(id => allScanPaths.some(sp => sp.id === id)));
            } else {
                activeScanPathIds = new Set(allScanPaths.map(sp => sp.id));
            }
            renderScanPaths();
            scanPathsLoaded = true;
            checkInitialSearch();
        } catch (err) {
            console.error('Failed to fetch ScanPaths:', err);
        }
    }

    async function fetchTags() {
        try {
            allTags = await $.getJSON('/api/v1/tags');
            if (allTags.length === 0) {
                $tagFilterIcon.addClass('disabled').attr('title', 'no tags in use');
            } else {
                $tagFilterIcon.removeClass('disabled').attr('title', 'Filter by Tags');
            }
            
            const params = new URLSearchParams(window.location.search);
            const tParam = params.get('t');
            if (tParam) {
                const ids = tParam.split(',').map(Number);
                activeTagIds = new Set(ids.filter(id => allTags.some(t => t.id === id)));
            } else {
                activeTagIds = new Set();
            }

            const thParam = params.get('th');
            if (thParam && (thParam === 'And' || thParam === 'Or')) {
                tagHandling = thParam;
                $(`input[name="tag-handling"][value="${tagHandling}"]`).prop('checked', true);
            }

            renderTags();
            tagsLoaded = true;
            checkInitialSearch();
        } catch (err) {
            console.error('Failed to fetch Tags:', err);
        }
    }

    function renderScanPaths() {
        $scanPathsList.empty();
        allScanPaths.forEach(sp => {
            const isOn = activeScanPathIds.has(sp.id);
            const $li = $('<li>')
                .text(sp.name)
                .addClass(isOn ? 'on' : 'off')
                .on('click', (e) => {
                    e.stopPropagation();
                    if (activeScanPathIds.has(sp.id)) {
                        activeScanPathIds.delete(sp.id);
                    } else {
                        activeScanPathIds.add(sp.id);
                    }
                    renderScanPaths();
                    onSearchTriggered();
                });
            $scanPathsList.append($li);
        });
    }

    function renderTags() {
        $tagsList.empty();
        allTags.forEach(tag => {
            const isOn = activeTagIds.has(tag.id);
            const $li = $('<li>')
                .text(tag.value)
                .addClass(isOn ? 'on' : 'off')
                .on('click', (e) => {
                    e.stopPropagation();
                    if (activeTagIds.has(tag.id)) {
                        activeTagIds.delete(tag.id);
                    } else {
                        activeTagIds.add(tag.id);
                    }
                    renderTags();
                    onSearchTriggered();
                });
            $tagsList.append($li);
        });
    }

    $filterIcon.on('click', (e) => {
        e.stopPropagation();
        $tagFilterPopup.addClass('hidden');
        $filterPopup.toggleClass('hidden');
    });

    $tagFilterIcon.on('click', (e) => {
        if ($tagFilterIcon.hasClass('disabled')) return;
        e.stopPropagation();
        $filterPopup.addClass('hidden');
        $tagFilterPopup.toggleClass('hidden');
    });

    $tagFilterPopup.on('change', 'input[name="tag-handling"]', (e) => {
        tagHandling = $(e.target).val();
        onSearchTriggered();
    });

    $(document).on('click', (e) => {
        if (!$filterPopup.is(e.target) && $filterPopup.has(e.target).length === 0 && !$filterIcon.is(e.target)) {
            $filterPopup.addClass('hidden');
        }
        if (!$tagFilterPopup.is(e.target) && $tagFilterPopup.has(e.target).length === 0 && !$tagFilterIcon.is(e.target)) {
            $tagFilterPopup.addClass('hidden');
        }
    });

    const params = new URLSearchParams(window.location.search);
    const initialQuery = params.get('q');
    if (initialQuery) {
        $searchInput.val(initialQuery);
    }

    fetchScanPaths();
    fetchTags();

    let searchTimeout;
    $searchInput.on('input', function () {
        const query = $(this).val();
        if (query.includes(' ')) {
            $searchInput.addClass('invalid-input');
            $searchError.show();
        } else {
            $searchInput.removeClass('invalid-input');
            $searchError.hide();
        }

        clearTimeout(searchTimeout);
        searchTimeout = setTimeout(() => {
            onSearchTriggered();
        }, 500);
    });

    let wordTemplate;
    let locationTemplate;

    async function loadTemplates() {
        wordTemplate = await $.get('search-result-word.html');
        locationTemplate = await $.get('search-result-location.html');
    }

    async function performSearch(query) {
        if (!wordTemplate || !locationTemplate) {
            await loadTemplates();
        }
        $searchResultsContainer.empty();
        $searchSpinner.addClass('visible');

        try {
            const response = await $.ajax({
                url: '/api/v1/search',
                type: 'POST',
                contentType: 'application/json',
                data: JSON.stringify({
                    query: query,
                    searchPaths: Array.from(activeScanPathIds),
                    tags: Array.from(activeTagIds),
                    tagHandling: tagHandling
                })
            });

            renderResults(response);
        } catch (err) {
            console.error('Search failed:', err);
            $searchResultsContainer.append($('<p>').text('Search failed. Please try again.'));
        } finally {
            $searchSpinner.removeClass('visible');
        }
    }

    function positionTooltips() {
        $searchResultsContainer.find('.page-tooltip:visible').each(function() {
            this.style.left = '0';
            this.style.top = '100%';
            const rect = this.getBoundingClientRect();
            const margin = 8;
            const left = Math.max(margin, Math.min(rect.left, document.documentElement.clientWidth - rect.width - margin));
            const top = Math.max(margin, Math.min(rect.top, document.documentElement.clientHeight - rect.height - margin));
            this.style.left = `${left - rect.left}px`;
            this.style.top = `calc(100% + ${top - rect.top}px)`;
        });
    }

    function scheduleTooltipPosition() {
        requestAnimationFrame(positionTooltips);
    }

    window.addEventListener('resize', scheduleTooltipPosition);
    window.addEventListener('scroll', scheduleTooltipPosition, true);

    function renderPages($locationLi, location, searchTerm) {
        const $pages = $locationLi.find('.pages-list');
        location.pages.forEach((page, index) => {
            if (index > 0) $pages.append(document.createTextNode(', '));
            const $page = $('<span>').addClass('page-match');
            const $pageNumber = $('<span>').attr({ tabindex: '0', role: 'button', 'aria-expanded': 'false' }).text(page);
            const $tooltip = $('<span>').addClass('page-tooltip');
            const $content = $('<span>').attr('aria-live', 'polite');
            const $close = $('<button type="button">').addClass('tooltip-close').attr('aria-label', 'Close context').text('×');
            function closeTooltip(e) {
                e.stopPropagation();
                $page.removeClass('tooltip-pinned').addClass('tooltip-closed');
                $pageNumber.attr('aria-expanded', 'false');
                if (document.activeElement && $page[0].contains(document.activeElement)) document.activeElement.blur();
            }
            $close.on('click', closeTooltip);
            $tooltip.append($close, $content);
            $page.append($pageNumber, $tooltip);
            $pages.append($page);

            let loaded = false;
            let loading = false;
            async function loadMatches() {
                if (loaded || loading) return;
                loading = true;
                $content.empty().text('Loading context…');
                const occurrences = (location.occurrences || []).filter(occurrence => occurrence.page === page);
                const lines = [...new Set(occurrences.map(occurrence => occurrence.line))];
                try {
                    const contexts = await Promise.allSettled(lines.map(async line => {
                        if (line == null) return { line, response: null };
                        const url = `/api/v1/documents/${encodeURIComponent(location.documentId)}/pages/${page}/lines/${line}/around`;
                        return { line, response: await $.getJSON(url) };
                    }));
                    $content.empty();
                    if (contexts.length === 0) $content.text('No match locations available.');
                    contexts.forEach((result, index) => {
                        const $context = $('<span>').addClass('match-context');
                        const $open = $('<button type="button">').addClass('match-open').attr({ title: 'Open PDF at this page', 'aria-label': `Open PDF at page ${page}` }).text('🗗');
                        if (result.status === 'rejected') {
                            $context.text(`Could not load line ${lines[index]}. Move away and try again.`);
                        } else if (result.value.line == null) {
                            $context.text('Line unavailable; reindex the document to enable context.');
                        } else {
                            const { line, response } = result.value;
                            $context.append($('<strong>').text(`Page ${page}, line ${line}`));
                            response.lines.forEach(contextLine => {
                                const $line = $('<span>').addClass('context-line');
                                if (contextLine.page === page && contextLine.line === line) $line.addClass('selected');
                                $line.append($('<span>').addClass('context-position').text(`${contextLine.page}:${contextLine.line} `));
                                $line.append($('<span>').text(contextLine.text));
                                $context.append($line);
                            });
                        }
                        $open.on('click', function(e) {
                            closeTooltip(e);
                            if (window.showDocumentOverlay) window.showDocumentOverlay(location, searchTerm, page);
                        });
                        $context.prepend($open);
                        $content.append($context);
                    });
                    loaded = contexts.every(result => result.status === 'fulfilled');
                } catch (err) {
                    $content.text('Could not load context. Move away and try again.');
                } finally {
                    loading = false;
                    scheduleTooltipPosition();
                }
            }
            $page.on('mouseenter focusin', function() {
                if ($searchResultsContainer.find('.tooltip-pinned').not($page).length) return;
                $page.removeClass('tooltip-closed');
                loadMatches();
                scheduleTooltipPosition();
            });
            function pinTooltip() {
                const $previous = $searchResultsContainer.find('.tooltip-pinned').not($page);
                $previous.removeClass('tooltip-pinned').addClass('tooltip-closed');
                $previous.children('[role="button"]').attr('aria-expanded', 'false');
                $page.removeClass('tooltip-closed').addClass('tooltip-pinned');
                $pageNumber.attr('aria-expanded', 'true');
                loadMatches();
                scheduleTooltipPosition();
            }
            $page.on('click', function(e) {
                if (e.target === this || e.target === this.firstChild) {
                    pinTooltip();
                }
            });
            $pageNumber.on('keydown', function(e) {
                if (e.key === 'Enter' || e.key === ' ') {
                    e.preventDefault();
                    pinTooltip();
                }
            });
        });
    }

    function renderResults(response) {
        const results = response.results;
        const durationMs = response.durationMs;
        const formattedDuration = durationMs < 1000
            ? `${Math.round(durationMs)} ms`
            : `${(durationMs / 1000).toFixed(2)} s`;
        $searchResultsContainer.append(
            $('<small>').addClass('search-duration').text(`Search took ${formattedDuration}`)
        );

        if (!results || results.length === 0) {
            $searchResultsContainer.append($('<p>').text('No results found.'));
            return;
        }

        const $ul = $('<ul>');
        results.forEach(result => {
            const $wordLi = $(wordTemplate);
            const $header = $wordLi.find('.collapsible-header');
            const $chevron = $wordLi.find('.chevron');
            const $wordLabel = $wordLi.find('.word-label');
            const $locationsUl = $wordLi.find('.document-locations');
            
            $wordLabel.text(result.word);

            result.locations.forEach(location => {
                const $locationLi = $(locationTemplate);
                $locationLi.find('.document-name').text(location.documentName);
                const $link = $locationLi.find('.document-link');
                renderPages($locationLi, location, result.word);
                
                $link.on('click', function(e) {
                    e.preventDefault();
                    if (window.showDocumentOverlay) {
                        window.showDocumentOverlay(location, result.word);
                    }
                });

                $locationsUl.append($locationLi);
            });

            $header.on('click', function() {
                $chevron.toggleClass('collapsed');
                $locationsUl.toggleClass('collapsed');
            });

            $ul.append($wordLi);
        });

        $searchResultsContainer.append($ul);
    }

    function onSearchTriggered() {
        updateUrl();
        clearTimeout(searchTimeout);
        const query = $searchInput.val();
        if (query.includes(' ')) {
            return;
        }
        if (query.trim() === '') {
            $searchResultsContainer.empty();
            return;
        }
        performSearch(query);
    }

    $searchInput.on('keypress', function (e) {
        if (e.which === 13) { // Enter key
            e.preventDefault();
            onSearchTriggered();
        }
    });

    $searchIcon.on('click', function () {
        onSearchTriggered();
    });
});
