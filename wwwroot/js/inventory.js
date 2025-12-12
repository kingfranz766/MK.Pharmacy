document.addEventListener('DOMContentLoaded', () => {
    const tableBody = document.getElementById("invBody");
    const allRows = Array.from(tableBody.querySelectorAll("tr"));
    const pagination = document.querySelector(".pagination");
    const invCount = document.getElementById("invCount");

    const searchInput = document.getElementById("invSearch");
    const categorySelect = document.getElementById("invCategory");
    const brandSelect = document.getElementById("invBrand");
    const resetBtn = document.getElementById("invReset");
    const archivedBtn = document.querySelector(".btn-archived");

    // Add product modal selects for inline "Other"
    const productCategorySelect = document.getElementById('productCategorySelect');
    const productBrandSelect = document.getElementById('productBrandSelect');
    const newCategoryInput = document.getElementById('newCategoryInput');
    const newBrandInput = document.getElementById('newBrandInput');

    const rowsPerPage = 10;
    let currentPage = 1;
    let showingArchived = false;

    let quantitySortOrder = 'default'; // 'default', 'asc' (low to high), 'desc' (high to low)
    let originalRowsOrder = [...allRows]; // Store original order for resetting


    // Mark rows as archived
    allRows.forEach(row => {
        const isArchived = row.querySelector(".btn-toggle-archive")?.getAttribute("data-archived") === "true";
        row.setAttribute("data-archived", isArchived);
    });

    // Toggle inline new category/brand inputs
    if (productCategorySelect && newCategoryInput) {
        productCategorySelect.addEventListener('change', () => {
            newCategoryInput.style.display = productCategorySelect.value === 'other' ? 'block' : 'none';
        });
    }

    if (productBrandSelect && newBrandInput) {
        productBrandSelect.addEventListener('change', () => {
            newBrandInput.style.display = productBrandSelect.value === 'other' ? 'block' : 'none';
        });
    }

    // Filtering
    function getFilteredRows() {
        const term = searchInput.value.toLowerCase().trim();
        const category = categorySelect.value || "";
        const brand = brandSelect.value || "";

        return allRows.filter(row => {
            const sku = row.children[0].textContent.toLowerCase();
            const name = row.children[1].textContent.toLowerCase();
            const rowCat = row.getAttribute("data-category-id") || "";
            const rowBrand = row.getAttribute("data-brand-id") || "";
            const isArchived = row.getAttribute("data-archived") === "true";

            const matchesSearch = !term || sku.includes(term) || name.includes(term);
            const matchesCategory = category === "" || rowCat === category;
            const matchesBrand = brand === "" || rowBrand === brand;

            const matchesArchived = showingArchived ? isArchived : !isArchived;

            return matchesSearch && matchesCategory && matchesBrand && matchesArchived;
        });
    }

    function sortRowsByQuantity() {
        const filtered = getFilteredRows();

        // Create a shallow copy of the filtered array to avoid modifying the original
        const rowsToSort = [...filtered];

        if (quantitySortOrder === 'asc') {
            // Sort low to high
            rowsToSort.sort((a, b) => {
                const qtyCellA = a.querySelector('td:nth-child(6)');
                const qtyCellB = b.querySelector('td:nth-child(6)');

                // Try to get the number from inside the strong tag if it exists
                let qtyA = 0;
                let qtyB = 0;

                if (qtyCellA) {
                    const strongTag = qtyCellA.querySelector('strong');
                    const qtyText = strongTag ? strongTag.textContent.trim() : qtyCellA.textContent.trim();
                    qtyA = parseInt(qtyText.replace(/\D/g, '')) || 0;
                }

                if (qtyCellB) {
                    const strongTag = qtyCellB.querySelector('strong');
                    const qtyText = strongTag ? strongTag.textContent.trim() : qtyCellB.textContent.trim();
                    qtyB = parseInt(qtyText.replace(/\D/g, '')) || 0;
                }

                return qtyA - qtyB;
            });
        } else if (quantitySortOrder === 'desc') {
            // Sort high to low
            rowsToSort.sort((a, b) => {
                const qtyCellA = a.querySelector('td:nth-child(6)');
                const qtyCellB = b.querySelector('td:nth-child(6)');

                // Try to get the number from inside the strong tag if it exists
                let qtyA = 0;
                let qtyB = 0;

                if (qtyCellA) {
                    const strongTag = qtyCellA.querySelector('strong');
                    const qtyText = strongTag ? strongTag.textContent.trim() : qtyCellA.textContent.trim();
                    qtyA = parseInt(qtyText.replace(/\D/g, '')) || 0;
                }

                if (qtyCellB) {
                    const strongTag = qtyCellB.querySelector('strong');
                    const qtyText = strongTag ? strongTag.textContent.trim() : qtyCellB.textContent.trim();
                    qtyB = parseInt(qtyText.replace(/\D/g, '')) || 0;
                }

                return qtyB - qtyA;
            });
        }
        // If 'default', keep filtered order (which is original order)

        return rowsToSort;
    }

    // Function to update sort icon
    function updateSortIcon() {
        const header = document.getElementById('quantityHeader');
        const icon = header.querySelector('i');

        if (quantitySortOrder === 'asc') {
            icon.className = 'fas fa-sort-up ms-1';
            icon.title = 'Sorted: Low to High';
        } else if (quantitySortOrder === 'desc') {
            icon.className = 'fas fa-sort-down ms-1';
            icon.title = 'Sorted: High to Low';
        } else {
            icon.className = 'fas fa-sort ms-1';
            icon.title = 'Click to sort';
        }
    }

    // Quantity header click event
    document.getElementById('quantityHeader').addEventListener('click', () => {
        // Cycle through sort orders: default -> asc -> desc -> default
        if (quantitySortOrder === 'default') {
            quantitySortOrder = 'asc';
        } else if (quantitySortOrder === 'asc') {
            quantitySortOrder = 'desc';
        } else {
            quantitySortOrder = 'default';
        }

        updateSortIcon();
        renderTable();
    });

    // Render table
    function renderTable() {
        let filtered = getFilteredRows();

        // Apply quantity sorting if needed
        if (quantitySortOrder !== 'default') {
            filtered = sortRowsByQuantity();
        }

        const total = filtered.length;
        const totalPages = Math.max(1, Math.ceil(total / rowsPerPage));

        if (currentPage > totalPages) currentPage = totalPages;

        const start = (currentPage - 1) * rowsPerPage;
        const end = start + rowsPerPage;
        const visible = filtered.slice(start, end);

        tableBody.innerHTML = "";
        if (visible.length > 0) {
            // Clone the rows instead of moving them
            visible.forEach(r => {
                const clonedRow = r.cloneNode(true);
                tableBody.appendChild(clonedRow);
            });
        } else {
            const tr = document.createElement("tr");
            const td = document.createElement("td");
            td.colSpan = 8;
            td.className = "text-center text-muted";
            td.textContent = "No items found";
            tr.appendChild(td);
            tableBody.appendChild(tr);
        }

        invCount.textContent = total > 0
            ? `Showing ${start + 1} - ${Math.min(end, total)} of ${total}`
            : "Showing 0 of 0";

        // Pagination
        pagination.innerHTML = "";
        if (totalPages > 1) {
            const prev = document.createElement("li");
            prev.className = "page-item " + (currentPage === 1 ? "disabled" : "");
            prev.innerHTML = `<a class="page-link" href="#">Prev</a>`;
            prev.onclick = e => { e.preventDefault(); if (currentPage > 1) { currentPage--; renderTable(); } };
            pagination.appendChild(prev);

            for (let i = 1; i <= totalPages; i++) {
                const li = document.createElement("li");
                li.className = "page-item " + (i === currentPage ? "active" : "");
                li.innerHTML = `<a class="page-link" href="#">${i}</a>`;
                li.onclick = e => { e.preventDefault(); currentPage = i; renderTable(); };
                pagination.appendChild(li);
            }

            const next = document.createElement("li");
            next.className = "page-item " + (currentPage === totalPages ? "disabled" : "");
            next.innerHTML = `<a class="page-link" href="#">Next</a>`;
            next.onclick = e => { e.preventDefault(); if (currentPage < totalPages) { currentPage++; renderTable(); } };
            pagination.appendChild(next);
        }
    }

    // Filter event listeners
    searchInput.addEventListener("input", () => {
        currentPage = 1;
        renderTable();
    });
    categorySelect.addEventListener("change", () => {
        currentPage = 1;
        renderTable();
    });
    brandSelect.addEventListener("change", () => {
        currentPage = 1;
        renderTable();
    });

    resetBtn.addEventListener("click", e => {
        e.preventDefault();
        searchInput.value = "";
        categorySelect.value = "";
        brandSelect.value = "";
        showingArchived = false;
        archivedBtn.innerHTML = '<i class="fas fa-box-archive"></i> Show Archived';
        const banner = document.getElementById("archivedBanner");
        if (banner) banner.style.display = "none";
        currentPage = 1;

        // Reset sort order
        quantitySortOrder = 'default';
        updateSortIcon();

        renderTable();
    });

    // Archived toggle
    archivedBtn.addEventListener("click", () => {
        showingArchived = !showingArchived;
        archivedBtn.innerHTML = showingArchived
            ? '<i class="fas fa-box-open"></i> Show Active'
            : '<i class="fas fa-box-archive"></i> Show Archived';
        currentPage = 1;
        const banner = document.getElementById("archivedBanner");
        if (banner) banner.style.display = showingArchived ? "block" : "none";
        renderTable();
    });

    // Initial render
    renderTable();
    initializeProductStockOutHistory();

    // Sorting
    document.querySelectorAll("th.sortable").forEach(header => {
        header.addEventListener("click", () => {
            const table = header.closest("table");
            const tbody = table.querySelector("tbody");
            const rows = Array.from(tbody.querySelectorAll("tr"));
            const index = Array.from(header.parentNode.children).indexOf(header);
            const ascending = !header.classList.contains("asc");

            rows.sort((a, b) => {
                const cellA = a.children[index].innerText.trim().toLowerCase();
                const cellB = b.children[index].innerText.trim().toLowerCase();
                return ascending ? cellA.localeCompare(cellB) : cellB.localeCompare(cellA);
            });

            rows.forEach(row => tbody.appendChild(row));
            table.querySelectorAll("th").forEach(th => th.classList.remove("asc", "desc"));
            header.classList.add(ascending ? "asc" : "desc");
        });
    });

    // Edit modal population
    $(document).on("click", ".btn-edit-product", function () {
        const btn = $(this);
        $("#editItemModal input[name='Id']").val(btn.data("id"));
        $("#editItemModal input[name='StoreId']").val(btn.data("store"));
        $("#editItemModal input[name='Name']").val(btn.data("name"));
        $("#editItemModal input[name='Sku']").val(btn.data("sku"));
        $("#editItemModal input[name='CostPrice']").val(btn.data("cost"));
        $("#editItemModal input[name='SellingPrice']").val(btn.data("selling"));
        $("#editItemModal input[name='QuantityOnHand']").val(btn.data("qty"));
        $("#editItemModal select[name='CategoryId']").val(btn.data("category"));
        $("#editItemModal select[name='BrandId']").val(btn.data("brand"));
        $("#editItemModal select[name='OnHand']").val(btn.data("onhand"));
    });

    // Archive toggle modal
    document.addEventListener("click", e => {
        const toggleBtn = e.target.closest && e.target.closest(".btn-toggle-archive");
        if (!toggleBtn) return;

        const id = toggleBtn.getAttribute("data-id");
        const archivedAttr = (toggleBtn.getAttribute("data-archived") || "").toLowerCase();
        const isArchived = archivedAttr === "true";

        const archiveProductId = document.getElementById("archiveProductId");
        const archiveAction = document.getElementById("archiveAction");
        if (archiveProductId) archiveProductId.value = id;
        if (archiveAction) archiveAction.value = isArchived ? "unarchive" : "archive";

        const modalText = document.getElementById("archiveModalText");
        const confirmBtn = document.getElementById("confirmDeleteBtn");
        const modalTitle = document.getElementById("archiveModalTitle");

        if (modalTitle) modalTitle.textContent = isArchived ? "Unarchive Item" : "Archive Item";
        if (modalText) modalText.textContent = isArchived
            ? "Do you want to unarchive this product?"
            : "Do you want to archive this product?";

        if (confirmBtn) {
            confirmBtn.textContent = isArchived ? "Unarchive" : "Archive";
            confirmBtn.className = isArchived ? "btn btn-success" : "btn btn-warning";
        }
    });
});

// Batches Pagination Functionality
function initializeBatchesPagination() {
    // Event listener for when batches modal is shown
    document.querySelectorAll('[id^="viewBatchesModal-"]').forEach(modal => {
        modal.addEventListener('shown.bs.modal', function (event) {
            const modalId = this.id;
            const productId = modalId.replace('viewBatchesModal-', '');

            // Get batches data
            const batchesDataElement = document.getElementById(`batchesData-${productId}`);
            if (!batchesDataElement) return;

            const batches = JSON.parse(batchesDataElement.getAttribute('data-batches'));
            if (!batches || batches.length === 0) return;

            // Initialize batches pagination
            setupBatchesPagination(productId, batches);
        });
    });
}

// Setup batches pagination for a specific product
function setupBatchesPagination(productId, batches) {
    const batchesPerPage = 10;
    let currentPage = 1;
    const totalBatches = batches.length;
    const totalPages = Math.max(1, Math.ceil(totalBatches / batchesPerPage));

    // Function to render batches for current page
    function renderBatches() {
        const start = (currentPage - 1) * batchesPerPage;
        const end = start + batchesPerPage;
        const visibleBatches = batches.slice(start, end);
        const today = new Date().toISOString().split('T')[0]; // YYYY-MM-DD

        const batchesBody = document.getElementById(`batchesBody-${productId}`);
        const batchesCount = document.getElementById(`batchesCount-${productId}`);
        const paginationContainer = document.getElementById(`batchesPagination-${productId}`);

        // Clear existing content
        batchesBody.innerHTML = '';

        // Render batches rows
        visibleBatches.forEach(batch => {
            const batchDate = new Date(batch.expirationDate).toISOString().split('T')[0];
            const isExpired = batchDate < today;
            const isExpiringToday = batchDate === today;

            // Format the createdAt date
            let formattedCreatedAt = '-';
            if (batch.createdAt) {
                const createdAtDate = new Date(batch.createdAt);
                formattedCreatedAt = createdAtDate.toLocaleDateString('en-US', {
                    year: 'numeric',
                    month: 'short',
                    day: 'numeric'
                });
            }

            const row = document.createElement('tr');

            row.innerHTML = `
                <td>${formattedCreatedAt}</td>
                <td>${batch.batchNumber}</td>
                <td>${batch.sku || ''}</td>
                <td class="${isExpired ? 'text-danger fw-bold' : ''}">
                    ${batch.expirationDate}
                    ${isExpired ? '<span class="ms-1 badge bg-danger">Expired</span>' : ''}
                    ${isExpiringToday && !isExpired ? '<span class="ms-1 badge bg-warning text-dark">Expires Today</span>' : ''}
                </td>
                <td class="text-end">${batch.quantity}</td>
            `;

            batchesBody.appendChild(row);
        });

        // Update count display
        if (batchesCount) {
            batchesCount.textContent = totalBatches > 0
                ? `Showing ${start + 1} - ${Math.min(end, totalBatches)} of ${totalBatches}`
                : "Showing 0 of 0";
        }

        // Update pagination
        updateBatchesPagination(productId, currentPage, totalPages);
    }

    // Function to update pagination UI
    function updateBatchesPagination(productId, currentPage, totalPages) {
        const paginationContainer = document.getElementById(`batchesPagination-${productId}`);
        if (!paginationContainer) return;

        paginationContainer.innerHTML = '';

        if (totalPages > 1) {
            // Previous button
            const prevLi = document.createElement('li');
            prevLi.className = `page-item ${currentPage === 1 ? 'disabled' : ''}`;
            prevLi.innerHTML = `<a class="page-link" href="#" data-page="prev">Prev</a>`;
            prevLi.addEventListener('click', (e) => {
                e.preventDefault();
                if (currentPage > 1) {
                    currentPage--;
                    renderBatches();
                }
            });
            paginationContainer.appendChild(prevLi);

            // Page numbers
            for (let i = 1; i <= totalPages; i++) {
                const pageLi = document.createElement('li');
                pageLi.className = `page-item ${i === currentPage ? 'active' : ''}`;
                pageLi.innerHTML = `<a class="page-link" href="#" data-page="${i}">${i}</a>`;
                pageLi.addEventListener('click', (e) => {
                    e.preventDefault();
                    currentPage = i;
                    renderBatches();
                });
                paginationContainer.appendChild(pageLi);
            }

            // Next button
            const nextLi = document.createElement('li');
            nextLi.className = `page-item ${currentPage === totalPages ? 'disabled' : ''}`;
            nextLi.innerHTML = `<a class="page-link" href="#" data-page="next">Next</a>`;
            nextLi.addEventListener('click', (e) => {
                e.preventDefault();
                if (currentPage < totalPages) {
                    currentPage++;
                    renderBatches();
                }
            });
            paginationContainer.appendChild(nextLi);
        } else {
            // Single page or no pages
            const singleLi = document.createElement('li');
            singleLi.className = 'page-item active';
            singleLi.innerHTML = '<span class="page-link">1</span>';
            paginationContainer.appendChild(singleLi);
        }
    }

    // Initial render
    renderBatches();
}

// Stock Out Functionality
function initializeStockOutModal() {
    const productSelect = document.getElementById('stockOutProductSelect');
    const quantityInput = document.getElementById('stockOutQuantity');
    const quantityError = document.getElementById('quantityError');
    const stockOutForm = document.getElementById('stockOutForm');
    const notesField = document.getElementById('StockOut_Notes');
    const confirmBtn = document.getElementById('confirmStockOutBtn');

    if (productSelect) {
        // Add event listener for change
        productSelect.addEventListener('change', function () {
            const selectedOption = this.options[this.selectedIndex];

            // Get the current quantity
            const currentQty = parseInt(selectedOption.getAttribute('data-current-qty')) || 0;

            if (quantityInput) {
                // Set max and clear previous input
                quantityInput.max = currentQty;
                quantityInput.value = '';
                quantityInput.removeAttribute('disabled');

                // Clear any previous errors
                if (quantityError) {
                    quantityError.textContent = '';
                    quantityError.style.display = 'none';
                }
                quantityInput.classList.remove('is-invalid');

                // Enable/disable based on available stock
                if (currentQty <= 0) {
                    quantityInput.setAttribute('disabled', true);
                    if (quantityError) {
                        quantityError.textContent = 'Selected product has no stock available';
                        quantityError.style.display = 'block';
                    }
                    quantityInput.classList.add('is-invalid');
                }

                // Update confirm button state
                updateConfirmButtonState();
            }
        });

        // Also trigger change event on initial load if something is selected
        if (productSelect.value) {
            productSelect.dispatchEvent(new Event('change'));
        }
    }

    if (quantityInput) {
        // Real-time validation as user types
        quantityInput.addEventListener('input', function () {
            validateQuantityInput();
        });

        // Also validate on blur
        quantityInput.addEventListener('blur', function () {
            validateQuantityInput();
        });

        // Validate on keypress
        quantityInput.addEventListener('keydown', function (e) {
            if (e.key === 'Enter') {
                validateQuantityInput();
            }
        });
    }

    // Handle notes field to allow empty submission
    if (notesField) {
        notesField.addEventListener('blur', function () {
            if (this.value.trim() === '') {
                this.value = '-';
            }
        });

        // Also set default on form submit
        if (stockOutForm) {
            stockOutForm.addEventListener('submit', function (e) {
                if (notesField && notesField.value.trim() === '') {
                    notesField.value = '-';
                }
            });
        }
    }

    if (stockOutForm) {
        stockOutForm.addEventListener('submit', function (e) {
            if (!productSelect || !quantityInput) return true;

            const selectedProduct = productSelect.value;
            const quantity = parseInt(quantityInput.value) || 0;
            const maxQty = parseInt(quantityInput.max) || 0;
            const reasonSelect = document.querySelector('[name="StockOut.Reason"]');
            const reason = reasonSelect ? reasonSelect.value : '';

            // Validate required fields
            if (!selectedProduct) {
                e.preventDefault();
                alert('Please select a product');
                return false;
            }

            if (!reason) {
                e.preventDefault();
                alert('Please select a reason for stock out');
                return false;
            }

            if (quantity <= 0) {
                e.preventDefault();
                alert('Quantity must be greater than 0');
                return false;
            }

            if (quantity > maxQty) {
                e.preventDefault();
                alert(`Cannot remove more than ${maxQty} items`);
                return false;
            }

            // Show confirmation dialog
            const productName = productSelect.options[productSelect.selectedIndex].text.split(' - ')[0];

            if (!confirm(`Are you sure you want to remove ${quantity} items from ${productName}?\nReason: ${reason}`)) {
                e.preventDefault();
                return false;
            }

            return true;
        });
    }

    // Function to validate quantity input in real-time
    function validateQuantityInput() {
        if (!quantityInput) return;

        const maxQty = parseInt(quantityInput.max) || 0;
        const enteredQty = parseInt(quantityInput.value) || 0;
        const currentQty = maxQty; // Same as max

        if (quantityError) {
            if (enteredQty <= 0) {
                quantityError.textContent = 'Quantity must be greater than 0';
                quantityError.style.display = 'block';
                quantityInput.classList.add('is-invalid');
            } else if (enteredQty > maxQty) {
                quantityError.textContent = `Cannot remove more than ${maxQty} items (current stock: ${currentQty})`;
                quantityError.style.display = 'block';
                quantityInput.classList.add('is-invalid');
            } else if (enteredQty > currentQty * 0.5) {
                // Warning for removing more than 50% of stock
                quantityError.textContent = `Warning: Removing ${enteredQty} items (${Math.round((enteredQty / currentQty) * 100)}% of stock)`;
                quantityError.style.display = 'block';
                quantityError.className = 'text-warning';
                quantityInput.classList.remove('is-invalid');
            } else {
                quantityError.textContent = '';
                quantityError.style.display = 'none';
                quantityInput.classList.remove('is-invalid');
            }
        }

        updateConfirmButtonState();
    }

    // Function to update confirm button state
    function updateConfirmButtonState() {
        if (!confirmBtn || !quantityInput) return;

        const maxQty = parseInt(quantityInput.max) || 0;
        const enteredQty = parseInt(quantityInput.value) || 0;
        const isValid = enteredQty > 0 && enteredQty <= maxQty;

        if (isValid) {
            confirmBtn.removeAttribute('disabled');
            confirmBtn.classList.remove('btn-secondary');
            confirmBtn.classList.add('btn-warning');
        } else {
            confirmBtn.setAttribute('disabled', 'disabled');
            confirmBtn.classList.remove('btn-warning');
            confirmBtn.classList.add('btn-secondary');
        }
    }
}

// Product-Specific Stock Out History
function initializeProductStockOutHistory() {
    // Event delegation for buttons in batches modals
    document.addEventListener('click', function (e) {
        const btn = e.target.closest('.btn-view-stockout-history');
        if (!btn) return;

        e.preventDefault();

        const productId = btn.getAttribute('data-product-id');
        const productName = btn.getAttribute('data-product-name');

        if (productId) {
            loadProductStockOutHistory(productId, productName, 1);
        }
    });
}

function loadProductStockOutHistory(productId, productName, page) {
    const pageSize = 10;

    // Update modal title and product info
    const modalTitle = document.getElementById('productStockOutHistoryTitle');
    const productInfo = document.getElementById('productStockOutHistoryProductInfo');

    if (modalTitle) {
        modalTitle.textContent = `Stock Out History`;
    }

    if (productInfo) {
        productInfo.innerHTML = `<i class="fas fa-box"></i> Product: ${productName}`;
    }

    $.ajax({
        url: '/Inventory/GetProductStockOutHistory',
        type: 'GET',
        data: {
            productId: productId,
            page: page,
            pageSize: pageSize
        },
        success: function (response) {
            if (response.success) {
                renderProductStockOutHistory(
                    response.items,
                    response.totalCount,
                    page,
                    response.totalPages,
                    productId
                );
            } else {
                $('#productStockOutHistoryBody').html(
                    '<tr><td colspan="5" class="text-center text-danger">Error loading history</td></tr>'
                );
            }
        },
        error: function () {
            $('#productStockOutHistoryBody').html(
                '<tr><td colspan="5" class="text-center text-danger">Error loading history</td></tr>'
            );
        }
    });
}

function renderProductStockOutHistory(items, totalCount, currentPage, totalPages, productId) {
    const tbody = document.getElementById('productStockOutHistoryBody');
    const countSpan = document.getElementById('productStockOutHistoryCount');
    const pagination = document.getElementById('productStockOutHistoryPagination');

    if (!tbody) return;

    // Render table rows
    if (items.length === 0) {
        tbody.innerHTML = '<tr><td colspan="5" class="text-center text-muted">No stock out history found for this product</td></tr>';
    } else {
        let html = '';
        items.forEach(item => {
            html += `
                <tr>
                    <td>${item.formattedDate}</td>
                    <td class="text-end"><strong class="text-danger">${item.quantity}</strong></td>
                    <td>
                        <span class="badge bg-warning text-dark">${item.reason}</span>
                    </td>
                    <td>${item.notes || '-'}</td>
                </tr>
            `;
        });
        tbody.innerHTML = html;
    }

    // Update count
    if (countSpan) {
        const pageSize = 10;
        const start = ((currentPage - 1) * pageSize) + 1;
        const end = Math.min(start + pageSize - 1, totalCount);
        countSpan.textContent = totalCount > 0
            ? `Showing ${start} - ${end} of ${totalCount}`
            : "Showing 0 of 0";
    }

    // Update pagination
    if (pagination) {
        pagination.innerHTML = '';

        // Always show pagination when there are pages
        if (totalPages >= 1) {
            // Previous button (only show if more than 1 page)
            if (totalPages > 1) {
                const prevLi = document.createElement('li');
                prevLi.className = `page-item ${currentPage === 1 ? 'disabled' : ''}`;
                prevLi.innerHTML = `<a class="page-link" href="#" data-page="prev">Prev</a>`;
                prevLi.addEventListener('click', (e) => {
                    e.preventDefault();
                    if (currentPage > 1) {
                        currentPage--;
                        loadProductStockOutHistory(productId, '', currentPage);
                    }
                });
                pagination.appendChild(prevLi);
            }

            // Page numbers
            for (let i = 1; i <= totalPages; i++) {
                const pageLi = document.createElement('li');
                pageLi.className = `page-item ${i === currentPage ? 'active' : ''}`;
                pageLi.innerHTML = `<a class="page-link" href="#" data-page="${i}">${i}</a>`;
                pageLi.addEventListener('click', (e) => {
                    e.preventDefault();
                    currentPage = i;
                    loadProductStockOutHistory(productId, '', currentPage);
                });
                pagination.appendChild(pageLi);
            }

            // Next button (only show if more than 1 page)
            if (totalPages > 1) {
                const nextLi = document.createElement('li');
                nextLi.className = `page-item ${currentPage === totalPages ? 'disabled' : ''}`;
                nextLi.innerHTML = `<a class="page-link" href="#" data-page="next">Next</a>`;
                nextLi.addEventListener('click', (e) => {
                    e.preventDefault();
                    if (currentPage < totalPages) {
                        currentPage++;
                        loadProductStockOutHistory(productId, '', currentPage);
                    }
                });
                pagination.appendChild(nextLi);
            }
        }
    }

    // Show the modal
    const modal = new bootstrap.Modal(document.getElementById('productStockOutHistoryModal'));
    modal.show();
}


// Initialize when DOM is loaded
document.addEventListener('DOMContentLoaded', () => {
    initializeBatchesPagination();
});
