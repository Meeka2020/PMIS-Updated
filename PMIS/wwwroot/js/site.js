const navigation = document.getElementById('workspaceNavigation');
const menuButton = document.querySelector('[data-nav-toggle]');
const closeButton = navigation?.querySelector('[data-nav-close]');
const scrim = document.querySelector('.nav-scrim');
const workspaceBody = document.querySelector('.workspace-body');

if (navigation && menuButton && closeButton && scrim && workspaceBody) {
    const narrow = window.matchMedia('(max-width: 58rem)');
    const setMenu = (open, restoreFocus = false) => {
        const visible = narrow.matches && open;
        navigation.classList.toggle('is-open', visible);
        document.body.classList.toggle('nav-open', visible);
        menuButton.setAttribute('aria-expanded', String(visible));
        scrim.hidden = !visible;
        workspaceBody.inert = visible;
        if (visible) closeButton.focus();
        else if (restoreFocus && narrow.matches) menuButton.focus();
    };

    menuButton.addEventListener('click', () => setMenu(true));
    document.querySelectorAll('[data-nav-close]').forEach(control =>
        control.addEventListener('click', () => setMenu(false, true)));
    narrow.addEventListener('change', () => setMenu(false));
    document.addEventListener('keydown', event => {
        if (!navigation.classList.contains('is-open')) return;
        if (event.key === 'Escape') {
            event.preventDefault();
            setMenu(false, true);
        }
        if (event.key === 'Tab') {
            const controls = [...navigation.querySelectorAll('a[href], button')];
            const edge = event.shiftKey ? controls[0] : controls.at(-1);
            if (document.activeElement === edge) {
                event.preventDefault();
                (event.shiftKey ? controls.at(-1) : controls[0]).focus();
            }
        }
    });
}

document.querySelectorAll('[data-password-toggle]').forEach(button => {
    const password = document.getElementById(button.dataset.passwordToggle);
    if (!password) return;
    button.hidden = false;
    button.addEventListener('click', () => {
        const visible = password.type === 'password';
        password.type = visible ? 'text' : 'password';
        const icon = button.querySelector('[data-password-icon]');
        if (icon) {
            icon.classList.toggle('bi-eye-fill', !visible);
            icon.classList.toggle('bi-eye-slash-fill', visible);
        } else {
            button.textContent = visible ? 'Hide' : 'Show';
        }
        button.setAttribute('aria-label', visible ? 'Hide password' : 'Show password');
    });
});

const animationControl = document.querySelector('[data-login-motion]');
if (animationControl) {
    const intro = document.getElementById(animationControl.getAttribute('aria-controls'));
    if (intro) {
        animationControl.hidden = false;
        animationControl.addEventListener('click', () => {
            const paused = intro.classList.toggle('motion-paused');
            animationControl.setAttribute('aria-pressed', String(paused));
            animationControl.title = paused ? 'Play animation' : 'Pause animation';
            animationControl.querySelector('i')?.classList.toggle('bi-play-fill', paused);
            animationControl.querySelector('i')?.classList.toggle('bi-pause-fill', !paused);
        });
    }
}

document.querySelectorAll('form[data-validate]').forEach(form => {
    form.querySelectorAll('.input-validation-error').forEach(field => field.setAttribute('aria-invalid', 'true'));
    const error = form.querySelector('.input-validation-error, .validation-summary-errors');
    error?.focus();
    // Native constraint validation does not bubble.
    form.addEventListener('invalid', event => event.target.setAttribute('aria-invalid', 'true'), true);
    form.addEventListener('input', event => {
        if (event.target.validity?.valid && !event.target.classList.contains('input-validation-error'))
            event.target.removeAttribute('aria-invalid');
    });
});

document.querySelectorAll('[data-project-date]').forEach(group => {
    const field = group.querySelector('input[type="text"]');
    const picker = group.querySelector('input[type="date"]');
    const currentCalendar = group.hasAttribute('data-current-calendar');
    const syncPicker = () => {
        if (currentCalendar) return;
        const parts = /^(\d{1,2})\/(\d{1,2})\/(\d{4})$/.exec(field.value.trim());
        picker.value = parts ? `${parts[3]}-${parts[2].padStart(2, '0')}-${parts[1].padStart(2, '0')}` : '';
    };
    const setField = value => {
        field.value = value;
        field.dispatchEvent(new Event('input', { bubbles: true }));
    };
    picker.parentElement.hidden = false;
    syncPicker();
    field.addEventListener('input', syncPicker);
    picker.addEventListener('change', () => {
        if (picker.value) setField(picker.value.split('-').reverse().join('/'));
        if (currentCalendar) picker.value = '';
    });
});

document.querySelectorAll('select[data-formation-search]').forEach(select => {
    const wrapper = document.createElement('div');
    wrapper.className = 'formation-picker';
    const toggle = document.createElement('button');
    toggle.type = 'button';
    toggle.className = 'form-select formation-picker-toggle';
    toggle.setAttribute('aria-expanded', 'false');
    const popup = document.createElement('div');
    popup.className = 'formation-picker-popup';
    popup.id = `${select.id}-formation-options`;
    popup.hidden = true;
    toggle.setAttribute('aria-controls', popup.id);

    const search = document.createElement('input');
    search.type = 'search';
    search.className = 'form-control mb-1';
    search.placeholder = 'Search formations';
    search.autocomplete = 'off';
    search.setAttribute('aria-label', 'Search formations');
    search.setAttribute('aria-controls', select.id);

    const status = document.createElement('small');
    status.className = 'field-note';
    status.setAttribute('role', 'status');
    select.before(wrapper);
    wrapper.append(toggle, popup);
    popup.append(search, select, status);
    select.size = 7;

    const normalize = value => value.toLowerCase().replace(/[^\p{L}\p{N}]+/gu, ' ').trim();
    const options = Array.from(select.options).filter(option => option.value)
        .map(option => ({ option, label: normalize(option.textContent) }));
    const refresh = () => {
        const words = normalize(search.value).split(' ').filter(Boolean);
        let matches = 0;
        for (const { option, label } of options) {
            const matched = words.every(word => label.includes(word));
            option.hidden = !matched && !option.selected;
            if (matched) matches++;
        }
        status.textContent = words.length && matches === 0 ? 'No matching formations.' : '';
    };
    const updateToggle = () => {
        const display = select.selectedOptions[0]?.textContent.trim();
        toggle.textContent = display || 'Choose a formation';
        toggle.setAttribute('aria-label', `Formation: ${toggle.textContent}`);
    };
    const open = () => {
        popup.hidden = false;
        toggle.setAttribute('aria-expanded', 'true');
        search.focus();
    };
    const close = (focusToggle = false) => {
        popup.hidden = true;
        toggle.setAttribute('aria-expanded', 'false');
        search.value = '';
        refresh();
        if (focusToggle) toggle.focus();
    };
    toggle.addEventListener('click', () => popup.hidden ? open() : close());
    for (const label of select.labels) {
        label.addEventListener('click', event => {
            if (!popup.hidden) return;
            event.preventDefault();
            open();
        });
    }
    search.addEventListener('input', refresh);
    search.addEventListener('keydown', event => {
        if (event.key === 'Enter' || event.key === 'ArrowDown') {
            event.preventDefault();
            select.focus();
        }
    });
    select.addEventListener('change', () => {
        updateToggle();
        refresh();
    });
    select.addEventListener('click', event => {
        if (event.target instanceof HTMLOptionElement) close(true);
    });
    select.addEventListener('keydown', event => {
        if (event.key === 'Enter') {
            event.preventDefault();
            close(true);
        }
    });
    select.addEventListener('invalid', () => {
        if (popup.hidden) open();
    });
    wrapper.addEventListener('keydown', event => {
        if (event.key === 'Escape' && !popup.hidden) {
            event.preventDefault();
            close(true);
        }
    });
    wrapper.addEventListener('focusout', event => {
        if (!popup.hidden && event.relatedTarget && !wrapper.contains(event.relatedTarget)) close();
    });
    document.addEventListener('click', event => {
        if (!popup.hidden && !wrapper.contains(event.target) &&
            !Array.from(select.labels).some(label => label.contains(event.target))) close();
    });
    select.form?.addEventListener('reset', () => {
        requestAnimationFrame(() => {
            updateToggle();
            close();
        });
    });
    updateToggle();
});

document.querySelectorAll('[data-clear-project-form]').forEach(button => {
    button.hidden = false;
    button.addEventListener('click', () => {
        const fields = [...button.form.querySelectorAll('input:not([type="hidden"]):not([type="date"]), select, textarea')]
            .filter(field => !field.disabled && !field.readOnly);
        for (const field of fields) {
            field.value = '';
            field.classList.remove('input-validation-error');
            field.removeAttribute('aria-invalid');
            field.dispatchEvent(new Event('input', { bubbles: true }));
        }
        button.form.querySelectorAll('[data-valmsg-for], [data-valmsg-summary]').forEach(message => {
            message.textContent = '';
        });
        fields[0]?.focus();
    });
});
