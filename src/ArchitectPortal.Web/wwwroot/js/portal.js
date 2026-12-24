// Page behaviour shared by the staff pages and the customer pages.
(function () {
  'use strict';

  const body = document.body;

  // ---- Small helpers on forms and buttons ----

  // Choosing a file sends its form at once.
  document.addEventListener('change', function (event) {
    const input = event.target;
    if (input.matches('[data-autosubmit]') && input.files.length > 0) {
      input.closest('label').classList.add('disabled');
      input.form.requestSubmit();
    }
  });

  document.addEventListener('click', function (event) {
    // Copies the text of one field into another.
    const copyButton = event.target.closest('[data-copy-from]');
    if (copyButton) {
      const from = document.getElementById(copyButton.dataset.copyFrom);
      const to = document.getElementById(copyButton.dataset.copyTo);
      to.value = from.value;
    }

    if (event.target.closest('[data-print]')) {
      window.print();
    }
  });

  // A second click must not send the same form twice.
  document.addEventListener('submit', function (event) {
    const form = event.target;
    if (form.method !== 'post') {
      return;
    }

    if (form.dataset.sent) {
      event.preventDefault();
      return;
    }

    form.dataset.sent = '1';
  });

  // The browser's Back button can show the old page again, with its forms marked as sent.
  window.addEventListener('pageshow', function () {
    document.querySelectorAll('form[data-sent]').forEach(function (form) {
      delete form.dataset.sent;
    });
  });

  // ---- Tabs ----
  // A tab button has the id "open-documents" and its section has the id "pane-documents".
  // The open tab is kept in the address (#t-documents), so a refresh returns to it.

  function openTab(name) {
    const button = document.getElementById('open-' + name);
    if (button && !button.classList.contains('active')) {
      button.click();
    }
  }

  function namesOfOpenTabs(parent) {
    const buttons = parent.querySelectorAll('[data-bs-toggle="tab"].active');
    return Array.from(buttons).map(function (button) {
      return button.id.replace('open-', '');
    });
  }

  document.addEventListener('shown.bs.tab', function (event) {
    const button = event.target;
    if (button.closest('.page-tabs')) {
      history.replaceState(null, '', '#t-' + button.id.replace('open-', ''));
      button.scrollIntoView({ block: 'nearest', inline: 'center' });
    }

    scrollChatToEnd();
  });

  // Remember the open tabs when a form is sent, because the same page comes back after saving.
  document.addEventListener('submit', function (event) {
    if (event.target.method === 'post' && !event.defaultPrevented) {
      const saved = { page: location.pathname, open: namesOfOpenTabs(document) };
      sessionStorage.setItem('tabs', JSON.stringify(saved));
    }
  });

  function openFirstTabs() {
    const saved = JSON.parse(sessionStorage.getItem('tabs') || '{}');
    sessionStorage.removeItem('tabs');

    if (location.hash.startsWith('#t-')) {
      openTab(location.hash.replace('#t-', ''));
    } else if (saved.page === location.pathname) {
      saved.open.forEach(openTab);
    }
  }

  // A field that is not filled in may be on another tab. Open that tab, so that the browser can point to the field.
  document.addEventListener(
    'invalid',
    function (event) {
      const field = event.target;
      const pane = field.closest('.tab-pane');
      if (!pane || pane.classList.contains('active')) {
        return;
      }

      event.preventDefault();
      const problemOnOpenTab = document.querySelector('.tab-pane.active :invalid');
      if (problemOnOpenTab) {
        return;
      }

      openTab(pane.id.replace('pane-', ''));
      setTimeout(function () {
        field.reportValidity();
      }, 200);
    },
    true
  );

  // The Next button checks the fields on this tab before it opens the next one.
  document.addEventListener('click', function (event) {
    const nextButton = event.target.closest('[data-next-tab]');
    if (!nextButton) {
      return;
    }

    const missingField = nextButton.closest('.tab-pane').querySelector(':invalid');
    if (missingField) {
      missingField.reportValidity();
    } else {
      openTab(nextButton.dataset.nextTab);
    }
  });

  // ---- Icons and messages ----

  // Vuexy's icons: each <i data-feather="name"> is replaced by a drawing.
  function drawIcons() {
    if (window.feather) {
      feather.replace({ width: 14, height: 14 });
    }
  }

  function scrollChatToEnd() {
    const chat = document.getElementById('messages');
    if (chat) {
      chat.scrollTop = chat.scrollHeight;
    }
  }

  // The parts of the page that update live are remembered as the server sent them, before the icons are drawn.
  // Otherwise the drawings would look like a change.
  const contentFromServer = new Map();

  function contentOf(element) {
    // The security token is different each time, so it is left out of the comparison.
    return element.innerHTML.replace(/(name="__RequestVerificationToken"[^>]*value=")[^"]*/g, '$1');
  }

  function remember(element) {
    contentFromServer.set(element.id, contentOf(element));
  }

  document.querySelectorAll('[data-live]').forEach(remember);
  drawIcons();
  scrollChatToEnd();
  openFirstTabs();

  // ---- Live updates ----
  // Only pages of a signed-in person have a hub address.
  if (!body.dataset.hub || !window.signalR) {
    return;
  }

  async function refreshBell() {
    const response = await fetch(body.dataset.count, { headers: { Accept: 'application/json' } });
    if (!response.ok || response.redirected) {
      return;
    }

    const count = await response.json();
    const bell = document.querySelector('[data-bell]');
    bell.textContent = count > 99 ? '99+' : count;
    bell.hidden = count === 0;
  }

  // True while someone is typing in this part of the page, or has it open to fill in.
  function isInUse(element) {
    const focused = document.activeElement;
    if (element.contains(focused) && focused.matches('input, textarea, select')) {
      return true;
    }

    const fields = element.querySelectorAll('textarea, input:not([type=hidden]):not([type=checkbox])');
    const hasUnsavedText = Array.from(fields).some(function (field) {
      return field.value !== field.defaultValue;
    });
    return hasUnsavedText || element.querySelector('details[open]') !== null;
  }

  // Loads the page again in the background and replaces the parts marked data-live that changed.
  async function refreshPage() {
    const response = await fetch(location.href);
    if (!response.ok || response.redirected) {
      return;
    }

    const newPage = new DOMParser().parseFromString(await response.text(), 'text/html');
    let skippedSomething = false;

    document.querySelectorAll('[data-live]').forEach(function (oldPart) {
      const newPart = newPage.getElementById(oldPart.id);
      if (!newPart || contentOf(newPart) === contentFromServer.get(oldPart.id)) {
        return;
      }

      if (isInUse(oldPart)) {
        skippedSomething = true;
        return;
      }

      remember(newPart);
      const openTabs = namesOfOpenTabs(oldPart);
      oldPart.replaceWith(document.importNode(newPart, true));
      openTabs.forEach(openTab);
    });

    drawIcons();
    scrollChatToEnd();
    showUpdateNote(skippedSomething);
  }

  function showUpdateNote(skippedSomething) {
    const oldNote = document.querySelector('.live-note');
    if (oldNote) {
      oldNote.remove();
    }

    const note = document.createElement('div');
    note.className = 'alert alert-info live-note';
    note.setAttribute('role', 'status');
    note.textContent = skippedSomething
      ? 'This request changed. Refresh the page when you have finished typing.'
      : 'This request was just updated.';
    body.append(note);

    const showFor = skippedSomething ? 15000 : 4000;
    setTimeout(function () {
      note.remove();
    }, showFor);
  }

  // Several changes can arrive together, so wait a moment and refresh once.
  let refreshTimer;

  function refreshPageSoon() {
    clearTimeout(refreshTimer);
    refreshTimer = setTimeout(function () {
      refreshPage().catch(ignoreError);
    }, 300);
  }

  // A failed live update is not worth an error message: the page still works, and a refresh shows the change.
  function ignoreError() {}

  const requestElement = document.querySelector('[data-request]');
  const shownRequestId = requestElement ? requestElement.dataset.request : null;

  const connection = new signalR.HubConnectionBuilder()
    .withUrl(body.dataset.hub)
    .withAutomaticReconnect()
    .configureLogging(signalR.LogLevel.Error)
    .build();

  connection.on('requestChanged', function (requestId) {
    if (String(requestId) === shownRequestId) {
      refreshPageSoon();
    }
  });

  connection.on('notified', function () {
    refreshBell().catch(ignoreError);
    if (document.getElementById('notifications')) {
      refreshPageSoon();
    }
  });

  connection.onreconnected(function () {
    refreshBell().catch(ignoreError);
    if (shownRequestId) {
      refreshPageSoon();
    }
  });

  connection.start().catch(ignoreError);
  refreshBell().catch(ignoreError);
})();
